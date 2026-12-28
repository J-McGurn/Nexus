using Microsoft.EntityFrameworkCore;
using Nexus.Application.Calendars;
using Nexus.Domain.Calendars;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Calendars.Google;

/// <summary>Which of the user's events have a change that Google does not hold yet.</summary>
internal sealed class SendStates(IReadOnlyDictionary<Guid, (SendState State, string? Error)> byEvent)
{
    public static readonly SendStates None = new(new Dictionary<Guid, (SendState, string?)>());

    public static async Task<SendStates> ReadAsync(NexusDbContext db, Guid ownerId, CancellationToken cancellationToken)
    {
        var rows = await db.CalendarSyncOperations.AsNoTracking()
            .Where(o => o.OwnerId == ownerId && o.EventId != null
                && (o.State == SyncOperationState.Pending || o.State == SyncOperationState.Failed))
            .Select(o => new { EventId = o.EventId!.Value, o.State, o.LastErrorCode })
            .ToListAsync(cancellationToken);
        return new SendStates(rows
            .GroupBy(o => o.EventId)
            .ToDictionary(
                group => group.Key,
                group => group.FirstOrDefault(o => o.State == SyncOperationState.Failed) is { } refused
                    ? (SendState.Failed, refused.LastErrorCode)
                    : (SendState.Pending, (string?)null)));
    }

    /// <summary>The worse of the states of the rows given: an occurrence's own, and its series'.</summary>
    public (SendState State, string? Error) Of(params Guid[] rows)
    {
        var worst = (State: SendState.Sent, Error: (string?)null);
        foreach (var row in rows)
        {
            if (byEvent.TryGetValue(row, out var found) && found.State > worst.State)
            {
                worst = found;
            }
        }

        return worst;
    }
}
