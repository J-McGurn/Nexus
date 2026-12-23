namespace Nexus.Domain.Calendars;

/// <summary>
/// When an event happens: either whole days, with an exclusive end and no zone, or a timed range in an IANA zone.
/// It can only be built in a valid state.
/// </summary>
public sealed record EventSchedule
{
    /// <summary>The range of dates an event may use, the same as for tasks and projects.</summary>
    public static readonly DateOnly DateMinimum = new(2000, 1, 1);

    public static readonly DateOnly DateMaximum = new(2100, 12, 31);

    private EventSchedule()
    {
    }

    public bool IsAllDay { get; private init; }

    public DateOnly? StartDate { get; private init; }

    /// <summary>The day after the last day.</summary>
    public DateOnly? EndDate { get; private init; }

    public DateTime? StartLocal { get; private init; }

    public DateTime? EndLocal { get; private init; }

    public string? TimeZoneId { get; private init; }

    public DateTimeOffset? StartUtc { get; private init; }

    public DateTimeOffset? EndUtc { get; private init; }

    /// <summary>Whether the last day of an all-day event, or a day of a timed one, is in the allowed range.</summary>
    public static bool IsInRange(DateOnly day) => day >= DateMinimum && day <= DateMaximum;

    public static EventSchedule AllDay(DateOnly start, DateOnly endExclusive)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(endExclusive, start);
        if (!IsInRange(start) || !IsInRange(endExclusive.AddDays(-1)))
        {
            throw new ArgumentOutOfRangeException(nameof(start), "The dates are outside the allowed range.");
        }

        return new EventSchedule { IsAllDay = true, StartDate = start, EndDate = endExclusive };
    }

    /// <summary>
    /// A timed range from two wall-clock times in <paramref name="zone"/>. Null when the end is not after the start,
    /// judged by the instants, so that a change of clocks is taken into account.
    /// </summary>
    /// <param name="adjustments">How the two times had to be read on a day when the clocks change.</param>
    /// <param name="keepWallClock">
    /// Keeps the times as they were given, also one the clocks skip. A series is stored this way, so that the day it
    /// happens to start on does not change the time of all the others.
    /// </param>
    public static EventSchedule? Timed(
        DateTime startLocal,
        DateTime endLocal,
        TimeZoneInfo zone,
        out IReadOnlySet<LocalTimeAdjustment> adjustments,
        bool keepWallClock = false)
    {
        if (!IsInRange(DateOnly.FromDateTime(startLocal)) || !IsInRange(DateOnly.FromDateTime(endLocal)))
        {
            throw new ArgumentOutOfRangeException(nameof(startLocal), "The dates are outside the allowed range.");
        }

        var start = ZonedTime.Resolve(startLocal, zone);
        var end = ZonedTime.Resolve(endLocal, zone);
        adjustments = new[] { start.Adjustment, end.Adjustment }
            .Where(adjustment => adjustment != LocalTimeAdjustment.None)
            .ToHashSet();

        return end.Utc <= start.Utc
            ? null
            : new EventSchedule
            {
                StartLocal = keepWallClock ? DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified) : start.Local,
                EndLocal = keepWallClock ? DateTime.SpecifyKind(endLocal, DateTimeKind.Unspecified) : end.Local,
                TimeZoneId = zone.Id,
                StartUtc = start.Utc,
                EndUtc = end.Utc,
            };
    }

    /// <summary>
    /// A timed range between two instants, as a provider gives it, with wall-clock times in <paramref name="zone"/>.
    /// Unlike an event made in NEXUS, it may have no length.
    /// </summary>
    public static EventSchedule Instants(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone)
    {
        static DateTime Wall(DateTimeOffset instant, TimeZoneInfo zone) =>
            DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(instant, zone).DateTime, DateTimeKind.Unspecified);

        start = start.ToUniversalTime();
        end = end.ToUniversalTime();
        end = end < start ? start : end;
        return new EventSchedule
        {
            StartLocal = Wall(start, zone),
            EndLocal = Wall(end, zone),
            TimeZoneId = zone.Id,
            StartUtc = start,
            EndUtc = end,
        };
    }

    /// <summary>The day the event starts on: of an all-day event its first day, and otherwise in its own zone.</summary>
    public DateOnly FirstDay => IsAllDay ? StartDate!.Value : DateOnly.FromDateTime(StartLocal!.Value);

    /// <summary>
    /// The key of the occurrence of this series that falls on <paramref name="day"/>: its date and time in the series'
    /// zone, as the rule gives it. It does not move when the clocks do.
    /// </summary>
    public DateTime OccurrenceKey(DateOnly day) =>
        day.ToDateTime(IsAllDay ? TimeOnly.MinValue : TimeOnly.FromDateTime(StartLocal!.Value));

    /// <summary>
    /// The occurrence of this series on a day: the same number of days, or the same wall-clock start in the series'
    /// zone and the same length of time, as RFC 5545 has it.
    /// </summary>
    public EventSchedule On(DateOnly day)
    {
        if (IsAllDay)
        {
            var days = EndDate!.Value.DayNumber - StartDate!.Value.DayNumber;
            return new EventSchedule { IsAllDay = true, StartDate = day, EndDate = day.AddDays(days) };
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId!);
        var start = ZonedTime.Resolve(OccurrenceKey(day), zone);
        var end = start.Utc + (EndUtc!.Value - StartUtc!.Value);
        return new EventSchedule
        {
            StartLocal = start.Local,
            EndLocal = DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(end, zone).DateTime, DateTimeKind.Unspecified),
            TimeZoneId = TimeZoneId,
            StartUtc = start.Utc,
            EndUtc = end,
        };
    }

    /// <summary>The schedule as it was stored. The values are trusted: the database checks their shape.</summary>
    internal static EventSchedule Stored(
        bool isAllDay,
        DateOnly? startDate,
        DateOnly? endDate,
        DateTime? startLocal,
        DateTime? endLocal,
        string? timeZoneId,
        DateTimeOffset? startUtc,
        DateTimeOffset? endUtc) =>
        new()
        {
            IsAllDay = isAllDay,
            StartDate = startDate,
            EndDate = endDate,
            StartLocal = startLocal,
            EndLocal = endLocal,
            TimeZoneId = timeZoneId,
            StartUtc = startUtc,
            EndUtc = endUtc,
        };
}
