using System.Globalization;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Nexus.Infrastructure.Persistence;

/// <summary>
/// The optimistic concurrency token is PostgreSQL's <c>xmin</c> system column, mapped as a shadow property so that
/// the Domain knows nothing about it. No column is created for it. The API carries it as the string <c>version</c>.
/// </summary>
internal static class ConcurrencyToken
{
    public const string ColumnName = "xmin";

    public static string Format(uint value) => value.ToString(CultureInfo.InvariantCulture);

    public static uint Read(EntityEntry entry) => (uint)entry.Property(ColumnName).CurrentValue!;

    /// <summary>Makes the next save succeed only if the row still has this version.</summary>
    public static void SetExpected(EntityEntry entry, uint version) => entry.Property(ColumnName).OriginalValue = version;
}
