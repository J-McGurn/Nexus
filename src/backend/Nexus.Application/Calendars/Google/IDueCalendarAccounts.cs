namespace Nexus.Application.Calendars.Google;

/// <summary>An account whose sync is due, and whose it is. Nothing else about it.</summary>
public sealed record DueCalendarAccount(Guid AccountId, Guid OwnerId);

/// <summary>
/// The one question the background sync asks across users. Whatever is then done for an account is done as its
/// owner, through the ordinary ownership checks.
/// </summary>
public interface IDueCalendarAccounts
{
    Task<IReadOnlyList<DueCalendarAccount>> ListAsync(int limit, CancellationToken cancellationToken);
}
