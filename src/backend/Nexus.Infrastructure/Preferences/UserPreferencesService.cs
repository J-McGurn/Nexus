using Microsoft.EntityFrameworkCore;
using Npgsql;
using Nexus.Application.Ownership;
using Nexus.Application.Preferences;
using Nexus.Domain.Preferences;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Preferences;

/// <summary>
/// Reads and writes the preferences of the authenticated user. The owner is always taken from
/// <see cref="ICurrentUser"/>. Writing is an update first, which is atomic and last-write-wins, then an insert when
/// no row exists. Two first writes that race both reach the insert, one loses on the primary key, and the loser
/// repeats the update. A repeated request therefore has the same result as one request.
/// </summary>
public sealed class UserPreferencesService(NexusDbContext db, ICurrentUser currentUser, TimeProvider timeProvider)
    : IUserPreferencesService
{
    public async Task<UserPreferencesView> GetAsync(CancellationToken cancellationToken)
    {
        var userId = currentUser.GetRequiredUserId();

        // The query filter already limits this to the current user. The explicit condition makes the intent plain.
        var saved = await db.UserPreferences
            .AsNoTracking()
            .Where(p => p.OwnerId == userId)
            .Select(p => new { p.Theme, p.Accent, p.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);

        return saved is null
            ? new UserPreferencesView(UserPreferences.DefaultTheme, UserPreferences.DefaultAccent, IsSaved: false)
            : new UserPreferencesView(saved.Theme, saved.Accent, IsSaved: true, saved.TimeZoneId);
    }

    public async Task<UserPreferencesView> SaveAsync(
        ThemePreference theme, AccentPreference accent, string? timeZoneId, CancellationToken cancellationToken)
    {
        var userId = currentUser.GetRequiredUserId();
        var now = timeProvider.GetUtcNow();

        if (await UpdateAsync(userId, theme, accent, timeZoneId, now, cancellationToken) == 0)
        {
            try
            {
                db.UserPreferences.Add(new UserPreferences(userId, theme, accent, now, timeZoneId));
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // A concurrent first save inserted the row. Forget the failed insert and update that row.
                db.ChangeTracker.Clear();
                await UpdateAsync(userId, theme, accent, timeZoneId, now, cancellationToken);
            }
        }

        var kept = timeZoneId ?? (await GetAsync(cancellationToken)).TimeZoneId;
        return new UserPreferencesView(theme, accent, IsSaved: true, kept);
    }

    private Task<int> UpdateAsync(
        Guid userId,
        ThemePreference theme,
        AccentPreference accent,
        string? timeZoneId,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        db.UserPreferences
            .Where(p => p.OwnerId == userId)
            .ExecuteUpdateAsync(
                set =>
                {
                    set.SetProperty(p => p.Theme, theme)
                        .SetProperty(p => p.Accent, accent)
                        .SetProperty(p => p.UpdatedUtc, now);
                    if (timeZoneId is not null)
                    {
                        set.SetProperty(p => p.TimeZoneId, timeZoneId);
                    }
                },
                cancellationToken);
}
