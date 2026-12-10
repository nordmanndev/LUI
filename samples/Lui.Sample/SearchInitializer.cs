namespace Nordmann.LUI.Sample;

#pragma warning disable MA0004, CA1873 // the text of the class is the one of the documentation

/// <summary>
/// The application's own background start of the search (ADR-0076): the host comes up at once, and this service calls
/// <c>catalog.Initialize()</c> — the triggers and the first sync of the linked index, the typo dictionaries — until the
/// report says <c>Ready</c>. LUI never does it on its own, and offers no hosted service for it.
/// <para>
/// The class is the one of the README and of <c>docs/api.md</c>, character for character, and the one the tests of the
/// host pattern run (<c>HostPatternTests</c> compares all of them): the page cannot teach what no test has run. That is
/// why it stays as it is, with the awaits of the documentation.
/// </para>
/// </summary>
internal sealed class SearchInitializer(LuiCatalog catalog, ILogger<SearchInitializer> logger, TimeProvider? time = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var clock = time ?? TimeProvider.System;
        var pause = TimeSpan.FromSeconds(5);
        try
        {
            // Initialize() is idempotent and safe to repeat: repeat it until the report says Ready — also after a failure, which may be transient
            // (a busy file while another replica syncs), and while an index waits for a first sync that another process runs
            while (true)
            {
                try
                {
                    var report = await Task.Run(() => catalog.Initialize(cancellationToken: stoppingToken), stoppingToken);
                    if (report.Ready)
                    {
                        logger.LogInformation("Search initialized: {Report}", report);
                        return;
                    }

                    logger.LogInformation("Search is not ready yet: {Report}", report);
                    pause = TimeSpan.FromSeconds(5);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // a LuiInitializeException, or the error of SQLite itself before the first step: never let it escape — an exception that leaves
                    // ExecuteAsync stops the host. A permanent failure is logged again at every attempt
                    pause = TimeSpan.FromTicks(Math.Min(pause.Ticks * 2, TimeSpan.FromMinutes(1).Ticks));
                    logger.LogWarning(exception, "Search could not be initialized yet, trying again in {Pause}", pause);
                }

                await Task.Delay(pause, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // the host stops
        }
    }
}
#pragma warning restore CA1873, MA0004
