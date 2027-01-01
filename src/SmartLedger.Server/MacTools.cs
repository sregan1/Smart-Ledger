using System.Diagnostics;

namespace SmartLedger.Server;

/// <summary>Runs one of the small programs that come with macOS.</summary>
internal static class MacTools
{
    /// <summary>The code is -1 when it couldn't be run, or took too long.</summary>
    public static (int Code, string Text, string Errors) Run(string program, IEnumerable<string> arguments, TimeSpan limit, string input = "")
    {
        try
        {
            using var tool = Process.Start(new ProcessStartInfo(program, arguments) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var (text, errors) = (tool.StandardOutput.ReadToEndAsync(), tool.StandardError.ReadToEndAsync());
            tool.StandardInput.Write(input);
            tool.StandardInput.Close();
            // The Mac may be showing a window that nobody is there to answer.
            if (!tool.WaitForExit(limit)) { tool.Kill(); return (-1, "", ""); }
            return (tool.ExitCode, text.Result, errors.Result);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return (-1, "", e.Message); }
    }
}
