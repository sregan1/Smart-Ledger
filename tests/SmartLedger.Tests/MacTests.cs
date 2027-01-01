using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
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
