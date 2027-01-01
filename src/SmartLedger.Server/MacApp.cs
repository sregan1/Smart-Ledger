using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security;

namespace SmartLedger.Server;

/// <summary>
/// How Smart Ledger behaves when it's the app in a Mac's Applications folder.  Opening it makes sure it's running in the
/// background, and shows it in the browser.  The Mac then starts it again at each sign-in, as the service does on Windows.
/// </summary>
public static class MacApp
{
    /// <summary>What the Mac passes when it starts Smart Ledger itself.</summary>
    public const string Background = "background";
    public const string Label = "com.smartledger.server";
    private static readonly TimeSpan Quick = TimeSpan.FromSeconds(30);

    public static bool IsBundled => OperatingSystem.IsMacOS() && AppContext.BaseDirectory.Contains(".app/Contents/MacOS", StringComparison.Ordinal);

    /// <param name="Port">Where its own screens are.</param>
    /// <param name="Process">Which run of it wrote this.</param>
    public record Running(int Port, int Process, string Version);

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string AgentFile => Path.Combine(Home, "Library", "LaunchAgents", Label + ".plist");
    private static string LogFile => Path.Combine(Home, "Library", "Logs", "SmartLedger.log");
    private static string NoteFile(string root) => Path.Combine(root, "port");

    [DllImport("libc", EntryPoint = "getuid")]
    private static extern uint UserNumber();

    // Noted by the running copy, so opening the app finds the right one.  Each person on a Mac may have a different port.
    public static void Note(string root, Running running) => File.WriteAllText(NoteFile(root), string.Create(CultureInfo.InvariantCulture, $"{running.Port}\n{running.Process}\n{running.Version}\n"));

    public static Running? Read(string root)
    {
        try
        {
            var lines = File.ReadAllLines(NoteFile(root));
            return lines.Length >= 3 && int.TryParse(lines[0], CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536 && int.TryParse(lines[1], CultureInfo.InvariantCulture, out var process) ? new(port, process, lines[2]) : null;
        }
        catch (IOException) { return null; }
    }

    public static void Forget(string root) => File.Delete(NoteFile(root));

    /// <summary>The one used last time, if it's still free, so a bookmark keeps working.  The next one up is for the practice company.</summary>
    public static int ChoosePort(int? last, int usual, Func<int, bool> isFree)
    {
        foreach (var port in new[] { last ?? usual, usual }.Concat(Enumerable.Range(1, 100).Select(n => usual + n * 2)))
            if (isFree(port) && isFree(port + 1)) return port;
        return usual;
    }

    public static bool IsFree(int port)
    {
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            // A program listening on every address doesn't stop another from taking just this one, so ask whether anyone answers.
            try { using var answer = new TcpClient(address.AddressFamily); answer.Connect(address, port); return false; }
            catch (SocketException) { /* Nobody there. */ }
            try { var mine = new TcpListener(address, port); mine.Start(); mine.Stop(); }
            catch (SocketException e) when (e.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied) { return false; }
            catch (SocketException) { /* This kind of address isn't available at all. */ }
        }
        return true;
    }

    /// <summary>Tells the Mac what to start at sign-in.  It starts again after a crash, but not after being asked to stop.</summary>
    public static string Agent(string program, string log) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
          <key>Label</key><string>{Label}</string>
          <key>ProgramArguments</key><array><string>{SecurityElement.Escape(program)}</string><string>{Background}</string></array>
          <key>RunAtLoad</key><true/>
          <key>KeepAlive</key><dict><key>SuccessfulExit</key><false/></dict>
          <key>ExitTimeOut</key><integer>20</integer>
          <key>StandardOutPath</key><string>{SecurityElement.Escape(log)}</string>
          <key>StandardErrorPath</key><string>{SecurityElement.Escape(log)}</string>
        </dict>
        </plist>

        """;

    /// <summary>The process number in what launchctl says about a service, or null when it isn't running.</summary>
    public static int? ProcessIn(string description) => description.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("pid = ", StringComparison.Ordinal))
        .Select(l => int.TryParse(l[6..], CultureInfo.InvariantCulture, out var n) ? n : (int?)null).FirstOrDefault();

    public enum Opening
    {
        /// <summary>It's running in the background and shown, so this copy is finished.</summary>
        Done,
        /// <summary>The Mac wouldn't run it in the background, so this copy has to.</summary>
        RunHere,
        Failed,
    }

    /// <summary>What opening the app does.</summary>
    public static async Task<Opening> OpenAsync(string root, string version)
    {
        // Run from the download, the Mac would be told to start a copy that soon won't be there.
        if (AppContext.BaseDirectory.StartsWith("/Volumes/", StringComparison.Ordinal) || AppContext.BaseDirectory.Contains("/AppTranslocation/", StringComparison.Ordinal))
        {
            Tell("Drag Smart Ledger into your Applications folder first, then open it from there.");
            return Opening.Failed;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(AgentFile)!);
        Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
        var domain = $"gui/{UserNumber()}";
        var service = $"{domain}/{Label}";

        var agent = Agent(Environment.ProcessPath!, LogFile);
        var changed = !File.Exists(AgentFile) || File.ReadAllText(AgentFile) != agent;
        if (changed) { File.WriteAllText(AgentFile, agent); Control("bootout", service); }
        // Unloading takes a moment, so loading may need another try.
        for (var i = 0; i < 20 && Control("print", service).Code != 0; i++)
        {
            Control("enable", service);
            if (Control("bootstrap", domain, AgentFile).Code != 0) await Task.Delay(500);
        }
        if (Control("print", service).Code != 0) return Opening.RunHere;

        // After an update, the one still running is the old version.
        var old = Read(root) is { } before && before.Version != version && before.Process == ProcessIn(Control("print", service).Text);
        if (old) Control("kickstart", "-k", service); else Control("kickstart", service);

        for (var i = 0; i < 240; i++)
        {
            if (Read(root) is { } now && now.Version == version && now.Process == ProcessIn(Control("print", service).Text)) { Show(now.Port); return Opening.Done; }
            await Task.Delay(500);
        }
        Tell("Smart Ledger couldn't start.  What went wrong is written in Library/Logs/SmartLedger.log, in your home folder.");
        return Opening.Failed;

        static (int Code, string Text, string Errors) Control(params string[] arguments) => MacTools.Run("/bin/launchctl", arguments, Quick);
    }

    /// <summary>After the app is thrown away.  The books stay where they are.</summary>
    public static void StopStarting() => File.Delete(AgentFile);

    public static void Show(int port) => MacTools.Run("/usr/bin/open", [$"http://localhost:{port}"], Quick);

    // Passed as an argument, so nothing in the words can be read as part of the script.
    private static void Tell(string words) => MacTools.Run("/usr/bin/osascript",
        ["-e", "on run argv", "-e", "activate", "-e", "display dialog (item 1 of argv) with title \"Smart Ledger\" buttons {\"OK\"} default button 1", "-e", "end run", words], TimeSpan.FromMinutes(5));
}
