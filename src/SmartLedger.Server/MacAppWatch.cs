using System.Globalization;

namespace SmartLedger.Server;

/// <summary>
/// Notices when the Mac app is replaced or thrown away, which is how people update and remove apps on a Mac.  A new
/// version takes over by itself.  After it's thrown away, nothing is left trying to start it.
/// </summary>
public sealed class MacAppWatch(IHostApplicationLifetime life, ILogger<MacAppWatch> log) : BackgroundService
{
    public enum Change { None, Replaced, Gone }

    /// <summary>Waits for the same answer twice, because replacing an app takes a moment.</summary>
    public sealed class Judge(string? start)
    {
        private readonly string? first = start;
        private string? last = start;
        /// <param name="now">What's there, or null when nothing is.</param>
        public Change Look(string? now)
        {
            var settled = now == last;
            last = now;
            return !settled || now == first ? Change.None : now is null ? Change.Gone : Change.Replaced;
        }
    }

    private static string? Seen()
    {
        try
        {
            var program = new FileInfo(Environment.ProcessPath!);
            return program.Exists ? string.Create(CultureInfo.InvariantCulture, $"{program.LastWriteTimeUtc.Ticks} {program.Length} ") + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "Info.plist")) : null;
        }
        // Half copied.  It will be whole soon, or gone.
        catch (FileNotFoundException) { return "partly there"; }
        catch (DirectoryNotFoundException) { return null; }
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var judge = new Judge(Seen());
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stop))
        {
            Change change;
            try { change = judge.Look(Seen()); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            if (change == Change.None) continue;
            log.LogInformation("The app was {Change}.", change);
            if (change == Change.Gone) MacApp.StopStarting();
            // The Mac starts it again after anything but a clean finish, and that's the new version.
            else Environment.ExitCode = 1;
            life.StopApplication();
            return;
        }
    }
}
