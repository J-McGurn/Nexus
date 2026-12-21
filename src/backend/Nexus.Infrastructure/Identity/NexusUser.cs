using Microsoft.AspNetCore.Identity;

namespace Nexus.Infrastructure.Identity;

/// <summary>
/// The account. The user name is the email address, so Identity's unique index on the normalised user name
/// also makes the address unique in the database. The identifier is a <see cref="Guid"/>, and it is the only
/// thing that owned data and external logins refer to.
/// </summary>
public sealed class NexusUser : IdentityUser<Guid>
{
}
