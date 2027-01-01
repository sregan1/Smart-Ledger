using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SmartLedger.Data;
using SmartLedger.Server;

namespace SmartLedger.Tests;

public sealed class MacTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("SmartLedger.Keys").FullName;
    public void Dispose() => Directory.Delete(folder, recursive: true);

    private IDataProtector Protector(byte[]? key)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddDataProtection().SetApplicationName("SmartLedger").PersistKeysToFileSystem(new DirectoryInfo(folder));
        KeychainEncryptor.Use(services, key);
        return services.BuildServiceProvider().GetRequiredService<IDataProtectionProvider>().CreateProtector("test");
    }

    [Fact]
    public void Saved_passwords_need_the_key_from_the_keychain()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var saved = Protector(key).Protect("hunter2");
        // The next start reads it back.
        Assert.Equal("hunter2", Protector(key).Unprotect(saved));

        // The folder alone isn't enough, and holds nothing readable.
        var file = Assert.Single(Directory.GetFiles(folder));
        var text = File.ReadAllText(file);
        Assert.Contains("lockedWithKeychain", text);
        Assert.DoesNotContain("masterKey", text);
        Assert.DoesNotContain("unencrypted", text);
        Assert.ThrowsAny<CryptographicException>(() => Protector(RandomNumberGenerator.GetBytes(32)).Unprotect(saved));

        // Trying the wrong key does no harm to the right one.
        Assert.Equal("hunter2", Protector(key).Unprotect(saved));
    }

    [Fact]
    public void A_changed_key_file_is_refused()
    {
        var key = new KeychainKey(RandomNumberGenerator.GetBytes(32));
        var decryptor = new KeychainDecryptor(new ServiceCollection().AddSingleton(key).BuildServiceProvider());
        var locked = new KeychainEncryptor(key).Encrypt(new XElement("a", "b")).EncryptedElement;
        Assert.Equal("<a>b</a>", decryptor.Decrypt(locked).ToString());
        var bytes = Convert.FromBase64String(locked.Value);
        bytes[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => decryptor.Decrypt(new XElement("x", Convert.ToBase64String(bytes))));
        Assert.ThrowsAny<CryptographicException>(() => decryptor.Decrypt(new XElement("x", "AAAA")));
    }

    [Fact]
    public void Without_a_keychain_nothing_is_kept()
    {
        var first = Protector(null);
        var saved = first.Protect("hunter2");
        Assert.Equal("hunter2", first.Unprotect(saved));
        Assert.Empty(Directory.GetFiles(folder));
        Assert.ThrowsAny<CryptographicException>(() => Protector(null).Unprotect(saved));
    }

    [Fact]
    public void The_keychain_gives_the_same_key_every_time()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a Mac has a keychain.");
        var name = $"Smart Ledger test {Guid.NewGuid():N}";
        try
        {
            // Two at once, as when the app starts twice.
            var keys = new byte[]?[4];
            Parallel.For(0, keys.Length, i => keys[i] = MacKeychain.Key(name));
            Assert.Equal(32, keys[0]?.Length);
            Assert.All(keys, k => Assert.Equal(keys[0], k));
            Assert.Equal(keys[0], MacKeychain.Key(name));
        }
        finally { MacKeychain.Remove(name); }
    }

    [Fact]
    public void The_running_copy_says_where_it_is()
    {
        Assert.Null(MacApp.Read(folder));
        MacApp.Note(folder, new(5187, 4321, "1.2.3"));
        Assert.Equal(new(5187, 4321, "1.2.3"), MacApp.Read(folder));
        foreach (var bad in new[] { "", "5187", "x\n1\n1.0.0", "70000\n1\n1.0.0", "5187\nx\n1.0.0" })
        {
            File.WriteAllText(Path.Combine(folder, "port"), bad);
            Assert.Null(MacApp.Read(folder));
        }
        MacApp.Forget(folder);
        Assert.Null(MacApp.Read(folder));
        MacApp.Forget(folder);
    }

    [Fact]
    public void A_port_someone_else_has_is_passed_over()
    {
        static Func<int, bool> Taken(params int[] ports) => p => !ports.Contains(p);
        Assert.Equal(5185, MacApp.ChoosePort(null, 5185, Taken()));
        // A second person on the same Mac, and the port that goes with it for the practice company.
        Assert.Equal(5187, MacApp.ChoosePort(null, 5185, Taken(5185, 5186)));
        Assert.Equal(5187, MacApp.ChoosePort(null, 5185, Taken(5186)));
        // Last time's is kept, so a bookmark still works.
        Assert.Equal(5191, MacApp.ChoosePort(5191, 5185, Taken()));
        Assert.Equal(5185, MacApp.ChoosePort(5191, 5185, Taken(5192)));
    }

    [Fact]
    public void A_port_with_anyone_on_it_is_not_free()
    {
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.Any })
        {
            var other = new TcpListener(address, 0);
            other.Start();
            var port = ((IPEndPoint)other.LocalEndpoint).Port;
            Assert.False(MacApp.IsFree(port));
            other.Stop();
            Assert.True(MacApp.IsFree(port));
        }
    }

    [Fact]
    public void What_the_mac_is_told_to_start_survives_odd_folder_names()
    {
        var agent = XDocument.Parse(MacApp.Agent("/Users/a & b/<x>/Smart Ledger", "/Users/a & b/log"));
        var words = agent.Descendants("array").Single().Elements("string").Select(e => e.Value);
        Assert.Equal(["/Users/a & b/<x>/Smart Ledger", "background"], words);
        Assert.Equal(4321, MacApp.ProcessIn("com.smartledger.server = {\n\tstate = running\n\tpid = 4321\n}"));
        Assert.Null(MacApp.ProcessIn("com.smartledger.server = {\n\tstate = not running\n}"));
    }

    [Fact]
    public void Replacing_or_removing_the_app_is_noticed_once_it_settles()
    {
        static MacAppWatch.Change[] See(params string?[] seen) { var judge = new MacAppWatch.Judge("old"); return [.. seen.Select(judge.Look)]; }
        const MacAppWatch.Change none = MacAppWatch.Change.None;
        Assert.Equal([none, none], See("old", "old"));
        Assert.Equal([none, none, none, MacAppWatch.Change.Replaced], See(null, "part", "new", "new"));
        Assert.Equal([none, MacAppWatch.Change.Gone], See(null, null));
        // Moved away for a moment, and put back.
        Assert.Equal([none, none, none], See(null, "old", "old"));
    }

    [Theory]
    [InlineData("/Users/a/Dropbox", "/Users/a/Dropbox/Smart Ledger backups")]
    [InlineData("/Volumes/USB/", "/Volumes/USB/Smart Ledger backups")]
    [InlineData("/Users/a/Smart Ledger backups/", "/Users/a/Smart Ledger backups")]
    [InlineData("/", "/Smart Ledger backups")]
    public void Backup_copies_get_their_own_folder(string chosen, string expected) => Assert.Equal(expected, MacFolder.Within(chosen));

    [Fact]
    public void A_mac_shows_another_drive_as_a_folder()
    {
        Assert.True(BackupCopier.OnSameDrive("/Users/a/copies", "/Users/a/Library/Application Support/SmartLedger", onMac: true));
        Assert.False(BackupCopier.OnSameDrive("/Volumes/USB/copies", "/Users/a/Library/Application Support/SmartLedger", onMac: true));
    }

    [Fact]
    public void The_folder_window_is_asked_for_in_words_the_mac_understands()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a Mac can read it.");
        // Turned into a script without being run, since nobody is there to answer a window.
        var script = Path.Combine(folder, "ask.scpt");
        using var compile = Process.Start("/usr/bin/osacompile", ["-o", script, "-e", MacFolder.Question]);
        compile.WaitForExit();
        Assert.Equal(0, compile.ExitCode);
    }

    [Fact]
    public async Task The_mac_reads_the_words_on_a_receipt()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "Only a Mac has this reader.");
        SalesPdf.UseFonts();
        using var made = new MemoryStream();
        var pdf = new PdfDocument();
        using (var page = XGraphics.FromPdfPage(pdf.AddPage()))
        {
            var font = new XFont("Arial", 14);
            foreach (var (text, y) in new[] { ("Northwind Hosting", 60), ("Invoice date: March 5, 2026", 90), ("Hosting plan", 140), ("Total", 190) }) page.DrawString(text, font, XBrushes.Black, 60, y);
            foreach (var (text, y) in new[] { ("$40.00", 140), ("$43.30", 190) }) page.DrawString(text, font, XBrushes.Black, 420, y);
        }
        pdf.Save(made);
        var reader = new ReceiptReader(new DataPaths(folder), NullLogger<ReceiptReader>.Instance);

        // A scan, which is read as pictures of its pages.
        Check(await reader.ReadPictureAsync(made.ToArray(), isPdf: true));

        // The same page as a photo, and as a picture with a see-through background.
        var source = Path.Combine(folder, "page.pdf");
        await File.WriteAllBytesAsync(source, made.ToArray());
        foreach (var kind in new[] { "jpeg", "png" })
        {
            var photo = Path.Combine(folder, "page." + kind);
            using var convert = Process.Start("/usr/bin/sips", ["-s", "format", kind, "-Z", "2200", source, "--out", photo]);
            await convert.WaitForExitAsync();
            Check(await reader.ReadPictureAsync(await File.ReadAllBytesAsync(photo), isPdf: false));
        }

        static void Check(string? words)
        {
            Assert.NotNull(words);
            Assert.Contains("Northwind Hosting", words);
            Assert.Contains("March 5, 2026", words);
            // The amount stays on the same row as its label.
            Assert.Matches(@"(?m)^Total\b.*43\.30", words);
        }
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public async Task Other_people_on_the_mac_cannot_open_the_books()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has its own kind of permissions.");
        await using var server = new TestServer();
        await server.SetUpAsync();
        const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;
        // The test made this folder itself, open to everyone, so it had to be closed.
        Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(server.Root) & others);
        foreach (var made in new[] { "app.db", "keys", "backups" }) Assert.Equal(UnixFileMode.None, File.GetUnixFileMode(Path.Combine(server.Root, made)) & others);
        if (OperatingSystem.IsMacOS()) Assert.Contains("lockedWithKeychain", await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(Path.Combine(server.Root, "keys")))));
        Assert.EndsWith("/SmartLedger", DataFolder.Usual);
    }
}
