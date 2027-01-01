using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace SmartLedger.Core;

/// <summary>
/// The outside of a QuickBooks portable company file (.QBM).  It's one container holding many compressed parts: a list of
/// tables with their columns (reload.sql), and the rows of each table in a numbered part.  Only the tables and columns
/// asked for are ever turned into text, so tax IDs, bank numbers, and passwords in the file are never looked at.
/// </summary>
internal sealed partial class PortableFile
{
    /// <summary>A small file can unpack to an enormous one, so stop well before it fills the computer.</summary>
    private const int MaxPart = 512 * 1024 * 1024;
    private const uint LastSector = 0xFFFFFFFB;
    private static readonly byte[] Signature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];
    private static readonly Encoding Windows = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private sealed record Part(uint Start, long Size);
    private sealed record TableInfo(string File, string[] Columns);

    private readonly byte[] data;
    private readonly int sectorSize, miniSize;
    private readonly uint cutoff;
    private readonly uint[] next, miniNext;
    private readonly byte[] mini;
    private readonly Dictionary<string, Part> parts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, TableInfo> tables = new(StringComparer.OrdinalIgnoreCase);

    public static LedgerException Unreadable(string why) => new($"Smart Ledger can't read this portable file, because {why}.  Nothing was changed.  You can still bring in your history from a report: choose a CSV file instead.");

    public PortableFile(byte[] file)
    {
        data = file;
        if (file.Length < 512 || !file.AsSpan(0, 8).SequenceEqual(Signature))
            throw new LedgerException("That isn't a QuickBooks portable company file.  In QuickBooks, choose File, Create Copy, and then Portable company file.  A full backup (.QBB) or the company file itself (.QBW) can't be read here.");
        var (sectorShift, miniShift) = (Short(30), Short(32));
        if (sectorShift is not (9 or 12) || miniShift != 6) throw Unreadable("it's damaged");
        (sectorSize, miniSize, cutoff) = (1 << sectorShift, 1 << miniShift, Int(56));

        // The list of sectors that say which sector follows which.
        var maps = new List<uint>();
        for (var i = 0; i < 109; i++) maps.Add(Int(76 + 4 * i));
        for (uint at = Int(68), seen = 0; at <= LastSector; seen++)
        {
            if (seen > file.Length / sectorSize) throw Unreadable("it's damaged");
            var sector = Sector(at);
            for (var i = 0; i < sectorSize / 4 - 1; i++) maps.Add(BinaryPrimitives.ReadUInt32LittleEndian(sector[(4 * i)..]));
            at = BinaryPrimitives.ReadUInt32LittleEndian(sector[(sectorSize - 4)..]);
        }
        next = Numbers([.. maps.Where(m => m <= LastSector).SelectMany(m => Sector(m).ToArray())]);
        miniNext = Int(60) <= LastSector ? Numbers(Chain(Int(60))) : [];

        var folder = Chain(Int(48));
        mini = [];
        for (var at = 0; at + 128 <= folder.Length; at += 128)
        {
            var entry = folder.AsSpan(at, 128);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(entry[64..]);
            if (length is < 2 or > 64) continue;
            var (name, kind, start) = (Encoding.Unicode.GetString(entry[..(length - 2)]), entry[66], BinaryPrimitives.ReadUInt32LittleEndian(entry[116..]));
            if (kind == 5) mini = start <= LastSector ? Chain(start) : [];
            else if (kind == 2) parts[name] = new(start, BinaryPrimitives.ReadInt64LittleEndian(entry[120..]));
        }

        if (!parts.ContainsKey("reload.sql")) throw new LedgerException("That isn't a QuickBooks portable company file, or it's from a version that stores things differently.  In QuickBooks, choose File, Create Copy, and then Portable company file.");
        foreach (Match m in Layout().Matches(Windows.GetString(Unpack("reload.sql"))))
            tables[m.Groups["table"].Value] = new(m.Groups["file"].Value, [.. m.Groups["columns"].Value.Split(',').Select(c => c.Trim().Trim('"').ToLowerInvariant())]);
        if (tables.Count == 0) throw Unreadable("it doesn't list what's inside");
    }

    // Spelled out, so that a changed separator, quote, or text encoding is refused and not misread.
    [GeneratedRegex("""LOAD TABLE "[^"]+"\."(?<table>[^"]+)" \((?<columns>[^)]*)\)\s*FROM '[^']*/(?<file>\d+\.dat)'\s*FORMAT 'TEXT' QUOTES ON\s*ORDER OFF ESCAPES ON[^']*DELIMITED BY ','\s*ENCODING 'windows-1252'""", RegexOptions.IgnoreCase)]
    private static partial Regex Layout();

    private ushort Short(int at) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
    private uint Int(int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));

    private ReadOnlySpan<byte> Sector(uint number)
    {
        var at = (number + 1L) * sectorSize;
        if (at >= data.Length) throw Unreadable("part of it is missing");
        return data.AsSpan((int)at, (int)Math.Min(sectorSize, data.Length - at));
    }

    private static uint[] Numbers(byte[] bytes)
    {
        var all = new uint[bytes.Length / 4];
        for (var i = 0; i < all.Length; i++) all[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4 * i));
        return all;
    }

    private byte[] Chain(uint at)
    {
        using var result = new MemoryStream();
        for (var count = 0; at <= LastSector; count++)
        {
            if (at >= next.Length || count > next.Length) throw Unreadable("it's damaged");
            result.Write(Sector(at));
            at = next[at];
        }
        return result.ToArray();
    }

    private byte[] Packed(Part part)
    {
        if (part.Size > data.Length || part.Size < 0) throw Unreadable("it's damaged");
        if (part.Size == 0) return [];
        byte[] all;
        if (part.Size >= cutoff) all = Chain(part.Start);
        else
        {
            using var result = new MemoryStream();
            var at = part.Start;
            for (var count = 0; at <= LastSector && result.Length < part.Size; count++)
            {
                if (at >= miniNext.Length || count > miniNext.Length || (at + 1L) * miniSize > mini.Length) throw Unreadable("it's damaged");
                result.Write(mini, (int)at * miniSize, miniSize);
                at = miniNext[at];
            }
            all = result.ToArray();
        }
        return all.Length < part.Size ? throw Unreadable("part of it is missing") : all[..(int)part.Size];
    }

    private byte[] Unpack(string name)
    {
        if (!parts.TryGetValue(name, out var part)) throw Unreadable("part of it is missing");
        try
        {
            using var unzip = new ZLibStream(new MemoryStream(Packed(part)), CompressionMode.Decompress);
            using var result = new MemoryStream();
            var buffer = new byte[81920];
            for (int read; (read = unzip.Read(buffer)) > 0;)
            {
                if (result.Length + read > MaxPart) throw Unreadable("it's too large");
                result.Write(buffer, 0, read);
            }
            return result.ToArray();
        }
        catch (InvalidDataException) { throw Unreadable("it's locked with a password, or damaged"); }
    }

    public IEnumerable<string> Tables => tables.Keys;
    public bool Has(string table, params string[] columns) => tables.TryGetValue(table, out var info) && columns.All(info.Columns.Contains);

    /// <summary>The rows of a table, with only these columns, in this order.  A column the file doesn't have comes back empty.</summary>
    /// <param name="required">The ones it can't do without.</param>
    public List<string[]> Read(string table, string[] required, params string[] optional)
    {
        if (!tables.TryGetValue(table, out var info) || required.FirstOrDefault(c => !info.Columns.Contains(c)) is not null)
            throw Unreadable("it's from a version of QuickBooks that stores things differently");
        string[] wanted = [.. required, .. optional];
        var place = new int[info.Columns.Length];
        Array.Fill(place, -1);
        for (var i = 0; i < wanted.Length; i++) if (Array.IndexOf(info.Columns, wanted[i]) is >= 0 and var at) place[at] = i;

        var bytes = Unpack(info.File);
        var rows = new List<string[]>();
        var field = new MemoryStream();
        string[]? row = null;
        var (column, quoted) = (0, false);
        void EndField()
        {
            if (column >= place.Length) throw Unreadable("one of its lists isn't laid out as expected");
            row ??= NewRow(wanted.Length);
            if (place[column] >= 0) row[place[column]] = Windows.GetString(field.GetBuffer(), 0, (int)field.Length).Trim();
            field.SetLength(0);
            column++;
        }
        void EndRow()
        {
            EndField();
            if (column != place.Length) throw Unreadable("one of its lists isn't laid out as expected");
            rows.Add(row!);
            (row, column) = (null, 0);
        }
        for (var i = 0; i < bytes.Length; i++)
        {
            var c = bytes[i];
            if (c == '\\' && quoted && i + 1 < bytes.Length)
            {
                var code = bytes[++i];
                if (code == 'x' && i + 2 < bytes.Length && Hex(bytes[i + 1]) is >= 0 and var high && Hex(bytes[i + 2]) is >= 0 and var low) { field.WriteByte((byte)(high * 16 + low)); i += 2; }
                else field.WriteByte(code == 'n' ? (byte)'\n' : code);
            }
            else if (c == '\'')
            {
                if (quoted && i + 1 < bytes.Length && bytes[i + 1] == '\'') { field.WriteByte(c); i++; }
                else quoted = !quoted;
            }
            else if (quoted) field.WriteByte(c);
            else if (c == ',') EndField();
            else if (c == '\n') { if (column > 0 || field.Length > 0) EndRow(); }
            else if (c != '\r') field.WriteByte(c);
        }
        if (quoted) throw Unreadable("part of it is missing");
        if (column > 0 || field.Length > 0) EndRow();
        return rows;
    }

    private static string[] NewRow(int length) { var row = new string[length]; Array.Fill(row, ""); return row; }
    private static int Hex(byte c) => c is >= (byte)'0' and <= (byte)'9' ? c - '0' : (c | 0x20) is >= 'a' and <= 'f' and var letter ? letter - 'a' + 10 : -1;
}
