namespace Nexus.Domain.Ownership;

/// <summary>
/// Marks an entity that belongs to one user. Persistence applies a query filter, assigns the owner from the
/// authenticated user when the entity is added, and rejects any change of owner. See the architecture document.
/// </summary>
public interface IOwnedByUser
{
    /// <summary>The identifier of the user who owns the record. Never taken from a client.</summary>
    Guid OwnerId { get; }
}
