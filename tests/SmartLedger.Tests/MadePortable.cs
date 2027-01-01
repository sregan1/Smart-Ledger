using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace SmartLedger.Tests;

/// <summary>
/// Makes a QuickBooks portable file from scratch, for an invented company.  Real ones are somebody's private books, so
/// none are kept here.  It has the same container, layout, and quoting as a real one, with only the tables that are read.
/// </summary>
internal sealed class MadePortable
{
    public const string Income = "10", Cost = "12", Bank = "0", Card = "6", Receivable = "1", Payable = "5", OtherAsset = "2", FixedAsset = "3", OtherLiability = "7", Loan = "8", Equity = "9";
    public static readonly Dictionary<int, string> Views = new() { [1] = "CC_CHARGE", [2] = "DEPOSIT", [3] = "CHECK", [4] = "INVOICE", [5] = "SALES_RECEIPT", [6] = "CREDIT_MEMO", [7] = "PAYMENT", [8] = "JOURNAL", [9] = "BILL", [14] = "BILL_PAYMENT_CHECK", [26] = "TRANSFER" };
    private static readonly Dictionary<int, string> Places = new() { [1] = "abmc_credit_cardcharge", [2] = "abmc_deposit", [3] = "abmc_check", [4] = "abmc_invoice", [5] = "abmc_sales_receipt", [6] = "abmc_credit_memo", [7] = "abmc_received_payment", [8] = "abmc_general_journal", [9] = "abmc_bill", [14] = "abmc_bill_check", [26] = "abmc_transfer" };

    public sealed class Line(string account, decimal amount)
    {
        public string Account = account, Memo = "", Customer = "", Item = "", Cleared = "0";
        public decimal Amount = amount;
        public string Quantity = "", Price = "";
    }

    private readonly Dictionary<string, (string Name, string Type, string Parent, string Number, string Special, bool Hidden)> accounts = [];
    private readonly Dictionary<string, decimal> ends = [];
    private readonly Dictionary<string, (string[] Columns, List<string?[]> Rows)> tables = [];
    private int next = 100;
    /// <summary>Changes what QuickBooks says a balance is, without changing any transaction.</summary>
    public readonly Dictionary<string, decimal> Wrong = [];
    public string Rate = "1", Encoding1252 = "windows-1252";

    public MadePortable()
    {
        Table("abmc_customer_user", "customer_id", "name", "parent_id", "terms_id", "is_hidden_bool");
        Table("abmc_vendor_user", "vendor_id", "name", "tax_identifier", "parent_id", "terms_id", "is_1099_vendor_bool", "is_hidden_bool");
        Table("abmc_other_user", "other_id", "name", "parent_id");
        Table("abmc_terms", "terms_id", "name", "standard_due_days", "terms_type");
        Table("abmc_contacts", "contacts_abm_id", "name_id", "expired_date", "company_name", "first_name", "last_name", "telephone_num1", "email", "address_line1", "address_line2", "address_line3", "address_line4", "address_line5", "city", "state", "postal_code");
        Table("abmc_contacts_info", "channel_category_id", "field_value", "position", "name_id", "is_deleted_bool");
        Table("abmc_item_user", "item_id", "name", "parent_id", "item_type", "post_account_id", "sales_price_amt", "description", "is_hidden_bool");
        Table("abmc_transaction_link", "link_id", "transaction_id", "transaction_2_id", "link_type", "amount_amt", "is_memorized_transaction_bool");
        Table("abmc_lookup_txn_type", "id", "name", "description");
        foreach (var (id, name) in Views) Row("abmc_lookup_txn_type", $"{id}", name, null);
        foreach (var place in Places.Values.Append("abmc_estimate"))
        {
            Table($"{place}_header", "transaction_id", "doc_num", "memo", "due_date", "customer_id", "vendor_id", "exchange_rate");
            Table($"{place}_lineitem", "target_id", "transaction_id", "account_id", "amount_amt", "transaction_date", "transaction_view_type", "is_source_bool", "txn_line_order", "is_no_post_bool", "is_memorized_transaction_bool", "customer_id", "vendor_id", "memo", "quantity_qnty", "unit_price_amt", "cleared_type", "item_id");
        }
    }

    private void Table(string name, params string[] columns) => tables[name] = (columns, []);
    public void Row(string table, params string?[] values) => tables[table].Rows.Add(values);
    public void Drop(string table) => tables.Remove(table);

    public string Account(string name, string type, string parent = "", string number = "", string special = "", bool hidden = false)
    {
        var id = $"{++next}";
        accounts[id] = (name, type, parent, number, special, hidden);
        ends[id] = 0;
        return id;
    }
    public string Customer(string name, string parent = "", string terms = "", bool hidden = false) { var id = $"{++next}"; Row("abmc_customer_user", id, name, parent, terms, hidden ? "1" : "0"); return id; }
    public string Vendor(string name, bool is1099 = false) { var id = $"{++next}"; Row("abmc_vendor_user", id, name, "12-3456789", null, null, is1099 ? "1" : "0", "0"); return id; }

    public string Add(int view, string date, string number, string name, params Line[] lines) => AddDue(view, date, number, name, null, lines);
    /// <param name="name">A customer's or vendor's number.</param>
    public string AddDue(int view, string date, string number, string name, string? due, params Line[] lines)
    {
        var (id, place) = ($"{++next}", Places[view]);
        var isVendor = tables["abmc_vendor_user"].Rows.Any(r => r[0] == name);
        Row($"{place}_header", id, number, null, due is null ? null : $"{due} 00:00:00.000", isVendor ? null : name, isVendor ? name : null, Rate);
        // Stored backward, to show that the order comes from the numbers.
        foreach (var (l, i) in lines.Select((l, i) => (l, i)).Reverse())
        {
            Row($"{place}_lineitem", $"{++next}", id, l.Account, l.Amount.ToString(CultureInfo.InvariantCulture), $"{date} 00:00:00.000", $"{view}", i == 0 ? "1" : "0", $"{i}", "0", "0", l.Customer, null, l.Memo, l.Quantity, l.Price, l.Cleared, l.Item);
            if (ends.ContainsKey(l.Account)) ends[l.Account] += l.Amount;
        }
        return id;
    }
    /// <summary>QuickBooks keeps every link from both ends.</summary>
    public void Link(string one, string two, decimal amount, string type = "4")
    {
        Row("abmc_transaction_link", $"{++next}", one, two, type, (-amount).ToString(CultureInfo.InvariantCulture), "0");
        Row("abmc_transaction_link", $"{++next}", two, one, type, (-amount).ToString(CultureInfo.InvariantCulture), "0");
    }

    public byte[] Bytes(int sectorSize = 512)
    {
        Table("abmc_account_user", "account_id", "name", "is_hidden_bool", "parent_id", "type", "account_num");
        Table("abmc_account_internal", "account_id", "ending_balance_amt", "special_type");
        foreach (var (id, a) in accounts)
        {
            Row("abmc_account_user", id, a.Name, a.Hidden ? "1" : "0", a.Parent, a.Type, a.Number);
            Row("abmc_account_internal", id, (Wrong.TryGetValue(id, out var wrong) ? wrong : ends[id]).ToString(CultureInfo.InvariantCulture), a.Special);
        }
        var (layout, parts, file) = (new StringBuilder("-- Reload data\r\n"), new List<(string, byte[])> { ("header", Encoding.ASCII.GetBytes("PORTFILE")) }, 3001);
        foreach (var (name, (columns, rows)) in tables)
        {
            layout.Append($"\r\nLOAD TABLE \"QBAdminGroup\".\"{name}\" ({string.Join(",", columns.Select(c => $"\"{c}\""))})\r\n    FROM '***TEMPDIR***/{file}.dat'\r\n    FORMAT 'TEXT' QUOTES ON\r\n    ORDER OFF ESCAPES ON\r\n    CHECK CONSTRAINTS OFF COMPUTES OFF\r\n    STRIP OFF DELIMITED BY ','\r\n    ENCODING '{Encoding1252}'\r\ngo\r\n");
            parts.Add(($"{file++}.dat", Zip(string.Concat(rows.Select(r => string.Join(",", r.Select(Quote)) + "\r\n")))));
        }
        parts.Add(("reload.sql", Zip(layout.ToString())));
        return Container(parts, sectorSize);
    }

    private static string Quote(string? value)
    {
        if (value is null) return "";
        var text = new StringBuilder("'");
        foreach (var c in value) text.Append(c switch { '\'' => "''", '\\' => @"\\", < ' ' or > '~' => $@"\x{CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes([c])[0]:x2}", _ => c });
        return text.Append('\'').ToString();
    }
    private static byte[] Zip(string text)
    {
        using var result = new MemoryStream();
        using (var zip = new ZLibStream(result, CompressionLevel.Optimal)) zip.Write(Encoding.ASCII.GetBytes(text));
        return result.ToArray();
    }

    private static byte[] Container(List<(string Name, byte[] Data)> parts, int size)
    {
        var (sectors, next) = (new List<byte[]>(), new List<uint>());
        uint Put(byte[] data)
        {
            if (data.Length == 0) return 0xFFFFFFFE;
            var first = (uint)sectors.Count;
            for (var at = 0; at < data.Length; at += size)
            {
                var sector = new byte[size];
                data.AsSpan(at, Math.Min(size, data.Length - at)).CopyTo(sector);
                sectors.Add(sector);
                next.Add(at + size < data.Length ? (uint)sectors.Count : 0xFFFFFFFE);
            }
            return first;
        }
        byte[] Numbers(IEnumerable<uint> all, int pad) { var list = all.ToList(); while (list.Count % pad != 0) list.Add(0xFFFFFFFF); return [.. list.SelectMany(BitConverter.GetBytes)]; }

        var (small, smallNext, entries) = (new MemoryStream(), new List<uint>(), new List<(string Name, byte Kind, uint Start, long Size)>());
        foreach (var (name, data) in parts)
        {
            if (data.Length >= 4096) { entries.Add((name, 2, Put(data), data.Length)); continue; }
            var first = (uint)smallNext.Count;
            for (var at = 0; at < data.Length; at += 64)
            {
                var piece = new byte[64];
                data.AsSpan(at, Math.Min(64, data.Length - at)).CopyTo(piece);
                small.Write(piece);
                smallNext.Add(at + 64 < data.Length ? (uint)smallNext.Count + 1 : 0xFFFFFFFE);
            }
            entries.Add((name, 2, first, data.Length));
        }
        entries.Insert(0, ("Root Entry", 5, Put(small.ToArray()), small.Length));
        var folder = new byte[entries.Count * 128];
        foreach (var (e, i) in entries.Select((e, i) => (e, i)))
        {
            var at = folder.AsSpan(i * 128, 128);
            var name = Encoding.Unicode.GetBytes(e.Name + "\0");
            name.CopyTo(at);
            BinaryPrimitives.WriteUInt16LittleEndian(at[64..], (ushort)name.Length);
            at[66] = e.Kind;
            BinaryPrimitives.WriteUInt32LittleEndian(at[116..], e.Start);
            BinaryPrimitives.WriteInt64LittleEndian(at[120..], e.Size);
        }
        var (folderAt, miniAt) = (Put(folder), Put(Numbers(smallNext, size / 4)));
        var mapSectors = 1;
        while (mapSectors * (size / 4) < sectors.Count + mapSectors) mapSectors++;
        var mapAt = (uint)sectors.Count;
        for (var i = 0; i < mapSectors; i++) next.Add(0xFFFFFFFD);
        var map = Numbers(next, size / 4);

        var head = new byte[size];
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(head, 0);
        void Short(int at, int value) => BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(at), (ushort)value);
        void Int(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(head.AsSpan(at), value);
        Short(26, size == 512 ? 3 : 4); Short(28, 0xFFFE); Short(30, size == 512 ? 9 : 12); Short(32, 6);
        Int(44, (uint)mapSectors); Int(48, folderAt); Int(56, 4096); Int(60, miniAt); Int(68, 0xFFFFFFFE);
        for (var i = 0; i < 109; i++) Int(76 + 4 * i, i < mapSectors ? mapAt + (uint)i : 0xFFFFFFFF);
        return [.. head, .. sectors.SelectMany(s => s), .. map];
    }
}
