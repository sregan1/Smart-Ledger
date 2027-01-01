using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;

namespace SmartLedger.Server;

/// <summary>
/// Keeps one key in the Mac's login keychain, which locks everything that protects saved passwords.  The data folder
/// alone, on a stolen disk or in a backup, is then not enough to read them.
/// </summary>
/// <remarks>
/// It goes through the Mac's own security tool.  An app that isn't signed with a paid Apple account counts as a new
/// app after each update, so if it held the key itself, the Mac would ask for a password every time.  The cost is that
/// the person's other programs can ask for the key too.  Windows has the same limit, and SECURITY.md says so.
/// </remarks>
public static class MacKeychain
{
    public const string Name = "Smart Ledger";
    private const string Account = "saved-passwords";
    private const int KeyBytes = 32, NotFound = 44;

    /// <summary>The key, made the first time.  Null when the keychain can't be used, and then nothing should be saved.</summary>
    public static byte[]? Key(string name = Name)
    {
        var (code, key) = Find(name);
        // Only when it's certain there isn't one.  A locked keychain must not lead to a second key.
        if (code != NotFound) return key;
        // Sent as input, because anyone on the Mac can see what a program was started with.
        Run(["-i"], $"add-generic-password -a \"{Account}\" -s \"{name}\" -w {Convert.ToHexString(RandomNumberGenerator.GetBytes(KeyBytes))}\n");
        // Read back, so a key that wasn't kept is never used.  If another copy got there first, this is its key.
        return Find(name).Key;
    }

    public static void Remove(string name) => Run(["delete-generic-password", "-a", Account, "-s", name], "");

    private static (int Code, byte[]? Key) Find(string name)
    {
        var (code, text) = Run(["find-generic-password", "-a", Account, "-s", name, "-w"], "");
        if (code != 0) return (code, null);
        try { return Convert.FromHexString(text.Trim()) is { Length: KeyBytes } key ? (code, key) : (code, null); }
        catch (FormatException) { return (code, null); }
    }

    private static (int Code, string Text) Run(string[] arguments, string input)
    {
        try
        {
            using var tool = Process.Start(new ProcessStartInfo("/usr/bin/security", arguments) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false })!;
            var (text, errors) = (tool.StandardOutput.ReadToEndAsync(), tool.StandardError.ReadToEndAsync());
            tool.StandardInput.Write(input);
            tool.StandardInput.Close();
            // The Mac may be showing a window that nobody is there to answer.
            if (!tool.WaitForExit(TimeSpan.FromSeconds(30))) { tool.Kill(); return (-1, ""); }
            errors.Wait();
            return (tool.ExitCode, text.Result);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return (-1, ""); }
    }
}

/// <summary>The key from the keychain, for the parts that lock and unlock with it.</summary>
public sealed record KeychainKey(byte[] Bytes);

/// <summary>Locks the keys that protect saved passwords and sign-ins before they're written to the data folder.</summary>
public sealed class KeychainEncryptor(KeychainKey key) : IXmlEncryptor
{
    internal const int NonceBytes = 12, TagBytes = 16;

    public EncryptedXmlInfo Encrypt(XElement plaintextElement)
    {
        var plain = Encoding.UTF8.GetBytes(plaintextElement.ToString(SaveOptions.DisableFormatting));
        var locked = new byte[NonceBytes + TagBytes + plain.Length];
        var all = locked.AsSpan();
        RandomNumberGenerator.Fill(all[..NonceBytes]);
        using var aes = new AesGcm(key.Bytes, TagBytes);
        aes.Encrypt(all[..NonceBytes], plain, all[(NonceBytes + TagBytes)..], all.Slice(NonceBytes, TagBytes));
        return new EncryptedXmlInfo(new XElement("lockedWithKeychain", Convert.ToBase64String(locked)), typeof(KeychainDecryptor));
    }

    /// <summary>Without a key in the keychain, keys last only until the app closes, so nothing saved can be read from the disk.</summary>
    public static void Use(IServiceCollection services, byte[]? key)
    {
        // Replaces the folder.  A key is made at every start, and an unlocked one must never be written there.
        if (key is null) { services.Configure<KeyManagementOptions>(o => o.XmlRepository = new KeysInMemory()); return; }
        var held = new KeychainKey(key);
        services.AddSingleton(held);
        services.Configure<KeyManagementOptions>(o => o.XmlEncryptor = new KeychainEncryptor(held));
    }
}

internal sealed class KeysInMemory : IXmlRepository
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<XElement> keys = new();
    public IReadOnlyCollection<XElement> GetAllElements() => [.. keys.Select(k => new XElement(k))];
    public void StoreElement(XElement element, string friendlyName) => keys.Enqueue(new XElement(element));
}

/// <summary>Made by name when a key is read, which is why it finds what it needs this way.</summary>
public sealed class KeychainDecryptor(IServiceProvider services) : IXmlDecryptor
{
    public XElement Decrypt(XElement encryptedElement)
    {
        var locked = Convert.FromBase64String(encryptedElement.Value).AsSpan();
        const int start = KeychainEncryptor.NonceBytes + KeychainEncryptor.TagBytes;
        if (locked.Length < start) throw new CryptographicException("This key is damaged.");
        var plain = new byte[locked.Length - start];
        using var aes = new AesGcm(services.GetRequiredService<KeychainKey>().Bytes, KeychainEncryptor.TagBytes);
        aes.Decrypt(locked[..KeychainEncryptor.NonceBytes], locked[start..], locked.Slice(KeychainEncryptor.NonceBytes, KeychainEncryptor.TagBytes), plain);
        return XElement.Parse(Encoding.UTF8.GetString(plain));
    }
}
