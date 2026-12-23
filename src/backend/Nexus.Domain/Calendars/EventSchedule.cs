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
    public static EventSchedule? Timed(
        DateTime startLocal, DateTime endLocal, TimeZoneInfo zone, out IReadOnlySet<LocalTimeAdjustment> adjustments)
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
                StartLocal = start.Local,
                EndLocal = end.Local,
                TimeZoneId = zone.Id,
                StartUtc = start.Utc,
                EndUtc = end.Utc,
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
