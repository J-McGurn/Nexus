namespace Nexus.Api.Tests.Support;

/// <summary>A clock that tests move forward, so that session lifetimes can be tested without waiting.</summary>
internal sealed class MutableTimeProvider : TimeProvider
{
    private TimeSpan _offset;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;

    public void Advance(TimeSpan by) => _offset += by;
}
