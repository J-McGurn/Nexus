using Nexus.Application.Calendars.Google;
using Nexus.Application.Ownership;

namespace Nexus.Api.Calendars;

/// <summary>The background sync, from <c>Calendar:Sync</c>.</summary>
public sealed class CalendarSyncOptions
{
    public const string SectionName = "Calendar:Sync";

    public bool Enabled { get; set; } = true;

    /// <summary>How often the worker looks for accounts that are due. A request to sync now wakes it at once.</summary>
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>Wakes the worker, so that a change the user asked for does not wait for its next look.</summary>
public sealed class CalendarSyncSignal : IDisposable
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // It is already going to look.
        }
    }

    public Task WaitAsync(TimeSpan atMost, CancellationToken cancellationToken) => _signal.WaitAsync(atMost, cancellationToken);

    public void Dispose() => _signal.Dispose();
}

/// <summary>
/// Runs the sync of each account that is due, each in a scope of its own that acts for the account's owner. This is
/// the only code that says whom a scope acts for.
/// </summary>
public sealed class CalendarSyncRunner(IServiceScopeFactory scopes, ILogger<CalendarSyncRunner> logger)
{
    private const int Batch = 20;

    public async Task RunDueAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<DueCalendarAccount> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            due = await scope.ServiceProvider.GetRequiredService<IDueCalendarAccounts>().ListAsync(Batch, cancellationToken);
        }

        foreach (var account in due)
        {
            try
            {
                await RunAccountAsync(account, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                // One account that fails does not keep the others waiting.
                logger.LogError(exception, "The sync of account {AccountId} failed.", account.AccountId);
            }
        }
    }

    public async Task<SyncOutcome> RunAccountAsync(DueCalendarAccount account, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ActingOwner>().ActAs(account.OwnerId);
        return await scope.ServiceProvider.GetRequiredService<ICalendarSyncEngine>()
            .SyncAccountAsync(account.AccountId, cancellationToken);
    }
}

/// <summary>
/// The background sync, inside the API process. The lease on each account keeps two instances from working on the
/// same one. It does nothing where Google is not set up.
/// </summary>
public sealed class CalendarSyncWorker(
    CalendarSyncRunner runner,
    CalendarSyncSignal signal,
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<CalendarSyncWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = configuration.GetSection(CalendarSyncOptions.SectionName).Get<CalendarSyncOptions>() ?? new();
        if (!options.Enabled)
        {
            return;
        }

        await using (var scope = scopes.CreateAsyncScope())
        {
            if (!scope.ServiceProvider.GetRequiredService<IGoogleCalendarClient>().IsConfigured)
            {
                return;
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await runner.RunDueAsync(stoppingToken);
                await signal.WaitAsync(options.PollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                // For example the database is not there. It is tried again after the usual wait.
                logger.LogError(exception, "The calendar sync could not run.");
                await Task.Delay(options.PollInterval, stoppingToken);
            }
        }
    }
}
