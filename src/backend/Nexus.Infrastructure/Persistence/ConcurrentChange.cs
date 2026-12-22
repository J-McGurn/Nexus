using Microsoft.EntityFrameworkCore;

namespace Nexus.Infrastructure.Persistence;

/// <summary>
/// For state changes that take no version (archive, complete and the like). They are applied to whatever the record
/// is now. If another request saves the record between the load and the save, the change is tried again on the new
/// state, so the request still has the same effect.
/// </summary>
internal static class ConcurrentChange
{
    private const int Attempts = 3;

    public static async Task<ChangeOutcome> ApplyAsync<TEntity>(
        DbContext db,
        Func<CancellationToken, Task<TEntity?>> load,
        Func<TEntity, bool> change,
        CancellationToken cancellationToken)
        where TEntity : class
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            var entity = await load(cancellationToken);
            if (entity is null)
            {
                return ChangeOutcome.NotFound;
            }

            if (!change(entity))
            {
                return ChangeOutcome.Done;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return ChangeOutcome.Done;
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
            }
        }

        return ChangeOutcome.Conflict;
    }
}

internal enum ChangeOutcome
{
    Done,
    NotFound,
    Conflict,
}
