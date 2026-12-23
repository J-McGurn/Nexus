using Nexus.Application.Common;
using Nexus.Domain.Calendars;
using Nexus.Domain.Time;

namespace Nexus.Application.Calendars;

/// <summary>Validates calendar input and returns it normalised.</summary>
public static class CalendarRules
{
    /// <summary>The longest range of one read of items. A month view shows six weeks.</summary>
    public const int RangeMaxDays = 93;

    /// <summary>The most items one read returns.</summary>
    public const int ItemsMax = 2000;

    public const int SortOrderMax = 1000;

    public const string InvalidCalendarMessage = "Choose one of your calendars.";
    public const string CalendarHoldsNoEventsMessage = "Events cannot be added to this calendar.";
    public const string ReadOnlyCode = "calendar_read_only";
    public const string ReadOnlyMessage =
        "This Google calendar is read-only in NEXUS. Make this change in Google Calendar.";
    public const string ReconnectCode = "google_reauthorisation_required";
    public const string ReconnectMessage = "Connect Google again before changing its events.";
    public const string SeriesNotEditableCode = "recurrence_not_editable";
    public const string SeriesNotEditableMessage =
        "This recurring event uses a pattern NEXUS cannot edit. Edit it in Google Calendar.";
    public const string InvalidTimeZoneMessage = "The time zone must be an IANA name, such as Europe/London.";
    public const string EndNotAfterStartMessage = "The end must be after the start.";
    public const string ScopeRequiredMessage = "Say which occurrences to change: occurrence, following or series.";
    public const string OccurrenceRequiredMessage = "Say which occurrence to change.";
    public const string NoLaterOccurrencesMessage = "There are no later occurrences to change.";
    public const string OneOccurrenceCannotRepeatMessage =
        "One occurrence cannot repeat differently. Change this and following, or all occurrences.";

    public static (string Title, string? Description, string? Location) ValidateText(
        ValidationErrors errors, string? title, string? description, string? location)
    {
        var normalisedTitle = TextRules.Normalise(title);
        var normalisedDescription = TextRules.NormaliseOptional(description);
        var normalisedLocation = TextRules.NormaliseOptional(location);

        TextRules.RequireText(errors, "title", "title", normalisedTitle, CalendarEvent.TitleMaxLength);
        TextRules.CheckOptionalText(
            errors, "description", "description", normalisedDescription, CalendarEvent.DescriptionMaxLength, allowLineBreaks: true);
        TextRules.CheckOptionalText(
            errors, "location", "location", normalisedLocation, CalendarEvent.LocationMaxLength, allowLineBreaks: false);

        return (normalisedTitle, normalisedDescription, normalisedLocation);
    }

    /// <summary>The schedule that the input describes, or null with the reasons added to <paramref name="errors"/>.</summary>
    public static EventSchedule? ValidateSchedule(
        ValidationErrors errors,
        bool allDay,
        ScheduleInput input,
        out IReadOnlySet<LocalTimeAdjustment> adjustments,
        bool keepWallClock = false)
    {
        adjustments = new HashSet<LocalTimeAdjustment>();
        return allDay ? AllDay(errors, input) : Timed(errors, input, keepWallClock, out adjustments);
    }

    /// <summary>
    /// The rule that the input describes, without the end of one that ends after a number of occurrences: the service
    /// works that date out. Null with the reasons added to <paramref name="errors"/>.
    /// </summary>
    public static RecurrenceRule? ValidateRecurrence(ValidationErrors errors, RecurrenceInput input)
    {
        var valid = true;
        if (input.Interval is < 1 or > RecurrenceRule.IntervalMax)
        {
            errors.Add("recurrence.interval", $"The interval must be a number from 1 to {RecurrenceRule.IntervalMax}.");
            valid = false;
        }

        if (input.Frequency == RecurrenceFrequency.Weekly && input.Weekdays.Count == 0)
        {
            errors.Add("recurrence.weekdays", "Choose at least one day.");
            valid = false;
        }

        if (input.End == RecurrenceEnd.OnDate && (input.Until is not { } until || !EventSchedule.IsInRange(until)))
        {
            errors.Add("recurrence.until", "Give the date the repeat ends on.");
            valid = false;
        }

        if (input.End == RecurrenceEnd.After && input.Count is not (>= 1 and <= RecurrenceRule.CountMax))
        {
            errors.Add("recurrence.count", $"The number of occurrences must be from 1 to {RecurrenceRule.CountMax}.");
            valid = false;
        }

        return valid
            ? RecurrenceRule.Create(
                input.Frequency, input.Interval ?? 1, input.Weekdays, input.Monthly,
                input.End == RecurrenceEnd.OnDate ? input.Until : null)
            : null;
    }

    public static void ValidateDisplay(ValidationErrors errors, UpdateCalendarCommand command)
    {
        if (command.IsVisible is null)
        {
            errors.Add("isVisible", "Say whether the calendar is shown.");
        }

        if (command.ColourKey is null || !CalendarColours.All.Contains(command.ColourKey))
        {
            errors.Add("colourKey", $"The colour must be one of: {string.Join(", ", CalendarColours.All)}.");
        }

        if (command.SortOrder is not (>= 0 and <= SortOrderMax))
        {
            errors.Add("sortOrder", $"The position must be a number from 0 to {SortOrderMax}.");
        }
    }

    public static void ValidateRange(ValidationErrors errors, DateTimeOffset? from, DateTimeOffset? to)
    {
        if (from is null)
        {
            errors.Add("from", "Give the start of the range.");
        }

        if (to is null)
        {
            errors.Add("to", "Give the end of the range.");
        }

        if (from is { } start && to is { } end)
        {
            if (end <= start)
            {
                errors.Add("to", "The end of the range must be after its start.");
            }
            else if (end - start > TimeSpan.FromDays(RangeMaxDays))
            {
                errors.Add("to", $"The range must be at most {RangeMaxDays} days.");
            }

            // Far outside any date an event can have, and close enough to the limits of the calendar to overflow.
            if (start.Year < 1999 || end.Year > 2101)
            {
                errors.Add("from", "The range is outside the dates that the calendar supports.");
            }
        }
    }

    private static EventSchedule? AllDay(ValidationErrors errors, ScheduleInput input)
    {
        CheckDate(errors, "startDate", "start date", input.StartDate);
        if (input.EndDate is null)
        {
            errors.Add("endDate", "Give an end date.");
        }

        if (input.StartDate is not { } start || input.EndDate is not { } end || !EventSchedule.IsInRange(start))
        {
            return null;
        }

        if (end <= start)
        {
            errors.Add("endDate", EndNotAfterStartMessage);
            return null;
        }

        // The end is the day after the last day, so it is the last day that must be in range.
        CheckDate(errors, "endDate", "end date", end.AddDays(-1));
        return EventSchedule.IsInRange(end.AddDays(-1)) ? EventSchedule.AllDay(start, end) : null;
    }

    private static EventSchedule? Timed(
        ValidationErrors errors, ScheduleInput input, bool keepWallClock, out IReadOnlySet<LocalTimeAdjustment> adjustments)
    {
        adjustments = new HashSet<LocalTimeAdjustment>();
        if (input.StartLocal is null)
        {
            errors.Add("startLocal", "Give a start date and time.");
        }
        else
        {
            CheckDate(errors, "startLocal", "start date", DateOnly.FromDateTime(input.StartLocal.Value));
        }

        if (input.EndLocal is null)
        {
            errors.Add("endLocal", "Give an end date and time.");
        }
        else
        {
            CheckDate(errors, "endLocal", "end date", DateOnly.FromDateTime(input.EndLocal.Value));
        }

        var known = TimeZones.TryFind(input.TimeZoneId, out var zone);
        if (!known)
        {
            errors.Add("timeZoneId", InvalidTimeZoneMessage);
        }

        if (!known
            || input.StartLocal is not { } start || !EventSchedule.IsInRange(DateOnly.FromDateTime(start))
            || input.EndLocal is not { } end || !EventSchedule.IsInRange(DateOnly.FromDateTime(end)))
        {
            return null;
        }

        var schedule = EventSchedule.Timed(start, end, zone, out adjustments, keepWallClock);
        if (schedule is null)
        {
            errors.Add("endLocal", EndNotAfterStartMessage);
        }

        return schedule;
    }

    private static void CheckDate(ValidationErrors errors, string field, string label, DateOnly? date)
    {
        if (date is not { } value)
        {
            errors.Add(field, $"Give a {label}.");
        }
        else if (!EventSchedule.IsInRange(value))
        {
            errors.Add(field, $"The {label} must be between {EventSchedule.DateMinimum:yyyy-MM-dd} and {EventSchedule.DateMaximum:yyyy-MM-dd}.");
        }
    }
}
