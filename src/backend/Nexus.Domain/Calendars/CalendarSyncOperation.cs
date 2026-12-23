using Nexus.Domain.Ownership;

namespace Nexus.Domain.Calendars;

public enum SyncOperationKind
{
    Create,
    Update,
    Delete,

    /// <summary>A change to one occurrence of a series.</summary>
    InstanceUpdate,

    /// <summary>The removal of one occurrence of a series.</summary>
    InstanceDelete,
}

/// <summary>What an update changed. Only these are sent, so that everything else at the provider is left as it is.</summary>
[Flags]
public enum SyncFields
{
    None = 0,
    Title = 1,
    Description = 2,
    Location = 4,
    Schedule = 8,
    Recurrence = 16,
    All = Title | Description | Location | Schedule | Recurrence,
}

public enum SyncOperationState
{
    Pending,
    Done,

    /// <summary>The provider refused it. It stays until the user sends it again or gives it up.</summary>
    Failed,

    /// <summary>Overtaken: by a later change at the provider, or by the event's deletion.</summary>
    Cancelled,
}

/// <summary>
/// One change that has been saved in NEXUS and has still to be made at the provider: the outbox. It says what
/// changed, and the values are read from the event when it is sent.
/// </summary>
public sealed class CalendarSyncOperation : IOwnedByUser
{
    public const int ErrorCodeMaxLength = 64;

    private CalendarSyncOperation()
    {
    }

    public Guid Id { get; private set; }

    public Guid OwnerId { get; private set; }

    public Guid AccountId { get; private set; }

    public Guid CalendarId { get; private set; }

    /// <summary>The event's row, or null once it is deleted.</summary>
    public Guid? EventId { get; private set; }

    public string ExternalEventId { get; private set; } = string.Empty;

    /// <summary>
    /// The provider's identifier of a series whose own pending changes have to be sent first: the series an occurrence
    /// belongs to, or the one a new series was split from.
    /// </summary>
    public string? AfterExternalEventId { get; private set; }

    public SyncOperationKind Kind { get; private set; }

    public SyncFields Fields { get; private set; }

    /// <summary>For an occurrence: the date and time its series' rule gave it, in the series' zone.</summary>
    public DateTime? OriginalStartLocal { get; private set; }

    /// <summary>For a deletion: the version of the event that the user deleted.</summary>
    public string? Etag { get; private set; }

    /// <summary>The event's title when the change was made, for a notice about it. Personal data.</summary>
    public string EventTitle { get; private set; } = string.Empty;

    public SyncOperationState State { get; private set; }

    public int Attempts { get; private set; }

    public DateTimeOffset NextAttemptUtc { get; private set; }

    public string? LastErrorCode { get; private set; }

    /// <summary>When the user saved the change. It decides what is later when the provider's copy changed too.</summary>
    public DateTimeOffset RequestedUtc { get; private set; }

    public DateTimeOffset? CompletedUtc { get; private set; }

    public static CalendarSyncOperation Queue(
        Guid ownerId,
        Guid accountId,
        Guid calendarId,
        SyncOperationKind kind,
        CalendarEvent row,
        SyncFields fields,
        string? afterExternalEventId,
        DateTimeOffset now) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            OwnerId = ownerId,
            AccountId = accountId,
            CalendarId = calendarId,
            Kind = kind,
            EventId = kind == SyncOperationKind.Delete ? null : row.Id,
            ExternalEventId = row.ExternalEventId!,
            AfterExternalEventId = afterExternalEventId,
            Fields = fields,
            OriginalStartLocal = row.OriginalStartLocal,
            Etag = row.ExternalEtag,
            EventTitle = row.Title,
            NextAttemptUtc = now,
            RequestedUtc = now,
        };

    public void Attempt() => Attempts++;

    /// <summary>The event has another identifier at the provider than was expected.</summary>
    public void Rename(string externalEventId) => ExternalEventId = externalEventId;

    public void Done(DateTimeOffset now) => Finish(SyncOperationState.Done, null, now);

    public void Cancel(DateTimeOffset now) => Finish(SyncOperationState.Cancelled, null, now);

    public void Fail(string code, DateTimeOffset now) => Finish(SyncOperationState.Failed, code, now);

    /// <summary>It could not be sent now. It is tried again, waiting longer each time.</summary>
    public void Postpone(string code, DateTimeOffset until)
    {
        LastErrorCode = Short(code);
        NextAttemptUtc = until;
    }

    /// <summary>The user asks for a refused change to be sent again.</summary>
    public void Retry(DateTimeOffset now)
    {
        State = SyncOperationState.Pending;
        Attempts = 0;
        NextAttemptUtc = now;
        LastErrorCode = null;
        CompletedUtc = null;
    }

    private void Finish(SyncOperationState state, string? code, DateTimeOffset now)
    {
        State = state;
        LastErrorCode = code is null ? null : Short(code);
        CompletedUtc = now;
    }

    private static string Short(string code) => code.Length > ErrorCodeMaxLength ? code[..ErrorCodeMaxLength] : code;
}
