using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Nexus.Infrastructure.Persistence;

/// <summary>
/// Runs a change in a serializable transaction, for a rule that spans several rows: two changes that are each right on
/// their own, but wrong together, such as two folders each moved into the other, cannot both commit. The database
/// aborts one of them, which is then run again against the new state.
/// </summary>
internal static class SerializableChange
{
    private const int Attempts = 5;

    /// <param name="change">The whole operation, including its reads. It must save its own changes.</param>
    /// <param name="conflict">The answer when the change keeps losing against others.</param>
    public static async Task<T> RunAsync<T>(
        DbContext db,
        Func<CancellationToken, Task<T>> change,
        Func<T> conflict,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                await using var transaction =
                    await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
                var result = await change(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
            catch (Exception exception) when (LostARace(exception))
            {
                db.ChangeTracker.Clear();
            }
        }

        return conflict();
    }

    // A serialisation failure or a deadlock, a row that changed under a tracked save, or a record that another change
    // deleted while this one was referring to it. Running again sees the new state and answers accordingly.
    private static bool LostARace(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException)
            {
                return true;
            }

            if (current is PostgresException
                {
                    SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected
                        or PostgresErrorCodes.ForeignKeyViolation,
                })
            {
                return true;
            }
        }

        return false;
    }
}
