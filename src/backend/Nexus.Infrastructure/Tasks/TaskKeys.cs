using Microsoft.EntityFrameworkCore;
using Nexus.Application.Ownership;
using Nexus.Application.Tasks;
using Nexus.Domain.Tasks;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Tasks;

/// <summary>
/// The current user's key prefixes and their counters. A number is taken by counting the row up in the database, which
/// locks it until the caller's transaction ends, so two requests can never be given the same number.
/// </summary>
public sealed class TaskKeys(NexusDbContext db, ICurrentUser currentUser) : ITaskKeys
{
    public async Task<bool> IsTakenAsync(string prefix, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return prefix == TaskKeySpace.UnfiledPrefix
            || await db.TaskKeySpaces.AsNoTracking().AnyAsync(s => s.OwnerId == ownerId && s.Prefix == prefix, cancellationToken);
    }

    public Task<bool> HasIssuedAsync(string prefix, CancellationToken cancellationToken)
    {
        var ownerId = currentUser.GetRequiredUserId();
        return db.TaskKeySpaces
            .AsNoTracking()
            .AnyAsync(s => s.OwnerId == ownerId && s.Prefix == prefix && s.LastNumber > 0, cancellationToken);
    }

    public async Task ReserveAsync(string prefix, CancellationToken cancellationToken)
    {
        RequireTransaction();
        db.TaskKeySpaces.Add(new TaskKeySpace(currentUser.GetRequiredUserId(), prefix));
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task ReleaseUnusedAsync(string prefix, CancellationToken cancellationToken)
    {
        RequireTransaction();
        var ownerId = currentUser.GetRequiredUserId();
        return db.TaskKeySpaces
            .Where(s => s.OwnerId == ownerId && s.Prefix == prefix && s.LastNumber == 0)
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> NextNumberAsync(string prefix, CancellationToken cancellationToken)
    {
        RequireTransaction();
        var ownerId = currentUser.GetRequiredUserId();
        var space = db.TaskKeySpaces.Where(s => s.OwnerId == ownerId && s.Prefix == prefix);

        var counted = await space.ExecuteUpdateAsync(
            set => set.SetProperty(s => s.LastNumber, s => s.LastNumber + 1), cancellationToken);
        if (counted == 1)
        {
            return await space.AsNoTracking().Select(s => s.LastNumber).SingleAsync(cancellationToken);
        }

        // The first task outside any project creates the space for such tasks.
        var created = new TaskKeySpace(ownerId, prefix);
        var number = created.Issue();
        db.TaskKeySpaces.Add(created);
        await db.SaveChangesAsync(cancellationToken);
        return number;
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Task keys are changed only inside the caller's transaction.");
        }
    }
}
