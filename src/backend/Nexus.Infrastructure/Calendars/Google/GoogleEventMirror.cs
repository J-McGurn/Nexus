using Nexus.Application.Calendars.Google;
using Nexus.Domain.Calendars;
using Nexus.Domain.Time;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>Turns what Google holds into what a mirrored row holds.</summary>
internal static class GoogleEventMirror
{
    public const string NoTitle = "(No title)";

    /// <summary>
    /// When a Google event happens, or null when it cannot be shown: it has no time, or is outside the dates the
    /// calendar supports.
    /// </summary>
    public static EventSchedule? Schedule(GoogleEvent source, string? calendarZone)
    {
        if (source.Start?.Date is { } first)
        {
            var end = source.End?.Date is { } given && given > first ? given : first.AddDays(1);
            return EventSchedule.IsInRange(first) && EventSchedule.IsInRange(end.AddDays(-1))
                ? EventSchedule.AllDay(first, end)
                : null;
        }

        if (source.Start?.DateTime is not { } start)
        {
            return null;
        }

        var zone = Zone(source.Start.TimeZone ?? calendarZone);
        var schedule = EventSchedule.Instants(start, source.End?.DateTime ?? start, zone);
        return EventSchedule.IsInRange(DateOnly.FromDateTime(schedule.StartLocal!.Value))
            && EventSchedule.IsInRange(DateOnly.FromDateTime(schedule.EndLocal!.Value))
            ? schedule
            : null;
    }

    /// <summary>The key of the occurrence that an instance replaces: its original start in the series' zone.</summary>
    public static DateTime? OriginalStart(GoogleEvent instance, CalendarEvent series)
    {
        var original = instance.OriginalStartTime;
        if (series.IsAllDay)
        {
            var day = original?.Date ?? (original?.DateTime is { } moment ? DateOnly.FromDateTime(moment.DateTime) : null);
            return day?.ToDateTime(TimeOnly.MinValue);
        }

        return original?.DateTime is { } instant
            ? DateTime.SpecifyKind(
                TimeZoneInfo.ConvertTime(instant, Zone(series.TimeZoneId)).DateTime, DateTimeKind.Unspecified)
            : original?.Date?.ToDateTime(TimeOnly.FromDateTime(series.StartLocal!.Value));
    }

    public static void Apply(
        CalendarEvent row, GoogleEvent source, EventSchedule schedule, DateTimeOffset now)
    {
        var rules = source.Recurrence.Where(line => line.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase)).ToList();
        var rule = rules.Count > 0 ? rules[0]["RRULE:".Length..] : null;
        // A rule too long to keep, or a second one, cannot be expanded. The series is then shown once, with a notice.
        if (rules.Count > 1 || rule?.Length > RecurrenceRule.TextMaxLength)
        {
            rule = "FREQ=UNSUPPORTED";
        }

        var extra = string.Join('\n', source.Recurrence.Where(line => !line.StartsWith("RRULE:", StringComparison.OrdinalIgnoreCase)));
        DateTimeOffset? until = null;
        if (rule is not null)
        {
            var zone = schedule.IsAllDay ? null : Zone(schedule.TimeZoneId);
            if (ProviderSeries.Until(rule, zone) is { } last)
            {
                // Past the end of the last occurrence in any zone.
                var length = schedule.IsAllDay
                    ? schedule.EndDate!.Value.DayNumber - schedule.StartDate!.Value.DayNumber
                    : (schedule.EndUtc!.Value - schedule.StartUtc!.Value).Days + 1;
                until = new DateTimeOffset(
                    (last.Day.DayNumber + length + 2 <= DateOnly.MaxValue.DayNumber
                        ? last.Day.AddDays(length + 2)
                        : DateOnly.MaxValue).ToDateTime(TimeOnly.MinValue),
                    TimeSpan.Zero);
            }
        }

        row.Mirror(
            ProviderText.Line(source.Summary, CalendarEvent.TitleMaxLength) ?? NoTitle,
            ProviderText.Lines(source.Description, CalendarEvent.DescriptionMaxLength),
            ProviderText.Line(source.Location, CalendarEvent.LocationMaxLength),
            schedule,
            rule,
            extra.Length == 0 ? null : extra,
            until,
            source.Etag is { Length: <= 256 } etag ? etag : null,
            source.Updated?.ToUniversalTime(),
            // Only a link a browser can safely follow.
            source.HtmlLink is { Length: <= CalendarEvent.ExternalLinkMaxLength } link
                && link.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? link : null,
            source.GuestCount,
            now);
    }

    private static TimeZoneInfo Zone(string? name) => TimeZones.TryFind(name, out var zone) ? zone : TimeZoneInfo.Utc;
}
