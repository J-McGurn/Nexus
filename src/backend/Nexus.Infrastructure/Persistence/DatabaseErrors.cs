using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Nexus.Infrastructure.Persistence;

internal static class DatabaseErrors
{
    /// <summary>
    /// Whether the database refused a statement because of a foreign key. Adding or changing a reference to a record
    /// that does not exist reports 23503. Deleting a record that is still referenced through <c>ON DELETE RESTRICT</c>
    /// reports 23001 on PostgreSQL 18.
    /// </summary>
    public static bool IsUniqueViolation(Exception exception) =>
        (exception is DbUpdateException ? exception.InnerException : exception) is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
        };

    public static bool IsForeignKeyViolation(Exception exception) =>
        (exception is DbUpdateException ? exception.InnerException : exception) is PostgresException
        {
            SqlState: PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.RestrictViolation,
        };
}
