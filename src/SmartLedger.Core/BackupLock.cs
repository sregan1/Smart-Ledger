using System.Buffers.Binary;
using System.Security.Cryptography;

namespace SmartLedger.Core;

/// <summary>The backup is locked, and no password or the wrong one was given.</summary>
public class LockedBackupException(string message) : LedgerException(message);

/// <summary>
/// Locks a backup with a password.  AES-256-GCM in 1 MB pieces, with a key made from the password by PBKDF2.
/// Every piece is tied to its place in the file, so one that's changed, moved, or missing is noticed.
/// </summary>
public static class BackupLock
{
    private static ReadOnlySpan<byte> Magic => "SLLOCK01"u8;
    private const int SaltBytes = 16, TagBytes = 16, NonceBytes = 12, PieceBytes = 1024 * 1024, Rounds = 600_000, MostRounds = 10_000_000;
    private const int HeaderBytes = 8 + 4 + SaltBytes;
    private const string Damaged = "That backup is damaged.  Choose a different one.";

    public static bool IsLocked(string file)
    {
        using var stream = File.OpenRead(file);
        Span<byte> start = stackalloc byte[Magic.Length];
        return stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) == start.Length && start.SequenceEqual(Magic);
    }

    public static void Lock(Stream from, Stream to, string password)
    {
        var header = new byte[HeaderBytes];
        Magic.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), Rounds);
        RandomNumberGenerator.Fill(header.AsSpan(12));
        to.Write(header);
        using var aes = Open(header, password);
        var tag = new byte[TagBytes];
        // An empty first piece tells a wrong password apart from a damaged file.
        aes.Encrypt(Nonce(0), Array.Empty<byte>(), Array.Empty<byte>(), tag, Place(header, 0, false));
        to.Write(tag);

        byte[] now = new byte[PieceBytes], next = new byte[PieceBytes], hidden = new byte[PieceBytes];
        var size = from.ReadAtLeast(now, PieceBytes, throwOnEndOfStream: false);
        for (long i = 1; ; i++)
        {
            var more = size == PieceBytes ? from.ReadAtLeast(next, PieceBytes, throwOnEndOfStream: false) : 0;
            aes.Encrypt(Nonce(i), now.AsSpan(0, size), hidden.AsSpan(0, size), tag, Place(header, i, more == 0));
            to.Write(hidden, 0, size);
            to.Write(tag);
            if (more == 0) return;
            (now, next, size) = (next, now, more);
        }
    }

    public static void Unlock(Stream from, Stream to, string? password)
    {
        var header = new byte[HeaderBytes];
        var tag = new byte[TagBytes];
        if (from.ReadAtLeast(header, HeaderBytes, throwOnEndOfStream: false) < HeaderBytes || !header.AsSpan(0, 8).SequenceEqual(Magic)
            || BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8)) is < 1 or > MostRounds
            || from.ReadAtLeast(tag, TagBytes, throwOnEndOfStream: false) < TagBytes) throw new LedgerException(Damaged);
        if (string.IsNullOrEmpty(password)) throw new LockedBackupException("This backup is locked.  Enter the password you chose for your backup copies.");
        using var aes = Open(header, password);
        try { aes.Decrypt(Nonce(0), Array.Empty<byte>(), tag, Array.Empty<byte>(), Place(header, 0, false)); }
        catch (AuthenticationTagMismatchException) { throw new LockedBackupException("That password doesn't open this backup.  Check it, and try again."); }

        const int full = PieceBytes + TagBytes;
        byte[] now = new byte[full], next = new byte[full], shown = new byte[PieceBytes];
        var size = from.ReadAtLeast(now, full, throwOnEndOfStream: false);
        for (long i = 1; ; i++)
        {
            if (size < TagBytes) throw new LedgerException(Damaged);
            var more = size == full ? from.ReadAtLeast(next, full, throwOnEndOfStream: false) : 0;
            var length = size - TagBytes;
            try { aes.Decrypt(Nonce(i), now.AsSpan(0, length), now.AsSpan(length, TagBytes), shown.AsSpan(0, length), Place(header, i, more == 0)); }
            catch (AuthenticationTagMismatchException) { throw new LedgerException(Damaged); }
            to.Write(shown, 0, length);
            if (more == 0) return;
            (now, next, size) = (next, now, more);
        }
    }

    private static AesGcm Open(byte[] header, string password) => new(Rfc2898DeriveBytes.Pbkdf2(password.Normalize(), header.AsSpan(12, SaltBytes), BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8)), HashAlgorithmName.SHA256, 32), TagBytes);

    /// <summary>Never repeats, because each file has its own salt and so its own key.</summary>
    private static byte[] Nonce(long piece) { var nonce = new byte[NonceBytes]; BinaryPrimitives.WriteInt64LittleEndian(nonce, piece); return nonce; }

    private static byte[] Place(byte[] header, long piece, bool isLast)
    {
        var place = new byte[HeaderBytes + 9];
        header.CopyTo(place, 0);
        BinaryPrimitives.WriteInt64LittleEndian(place.AsSpan(HeaderBytes), piece);
        place[^1] = isLast ? (byte)1 : (byte)0;
        return place;
    }
}
