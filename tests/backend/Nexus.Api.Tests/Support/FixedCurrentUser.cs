using Nexus.Application.Ownership;

namespace Nexus.Api.Tests.Support;

/// <summary>A current user chosen by the test, for tests that use the data layer without a request.</summary>
internal sealed class FixedCurrentUser(Guid? userId) : ICurrentUser
{
    public Guid? UserId { get; set; } = userId;
}
