namespace Nexus.Application.Ownership;

/// <summary>
/// The user that a piece of background work acts for. It is set once, in a scope of its own, and only the sync runner
/// sets it. A request's user always comes from its claims, whatever is set here.
/// </summary>
public sealed class ActingOwner
{
    public Guid? UserId { get; private set; }

    public void ActAs(Guid ownerId)
    {
        if (ownerId == Guid.Empty)
        {
            throw new ArgumentException("An owner is required.", nameof(ownerId));
        }

        if (UserId is not null)
        {
            throw new InvalidOperationException("This scope already acts for a user.");
        }

        UserId = ownerId;
    }
}
