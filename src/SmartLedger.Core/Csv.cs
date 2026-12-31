using System.Text;

namespace SmartLedger.Core;

/// <summary>Reads comma-separated files, including quoted fields that hold commas, quotes, or line breaks.</summary>
public static class Csv
{
    public static List<string[]> Parse(string text, int maxRows = 10_000)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        void EndField() { row.Add(field.ToString().Trim()); field.Clear(); }
        void EndRow()
        {
            EndField();
            if (row.Any(f => f.Length > 0)) rows.Add([.. row]);
            row.Clear();
            if (rows.Count > maxRows) throw new LedgerException($"That file has more than {maxRows:N0} rows.  Split it into smaller files.");
        }

        for (var i = text.StartsWith('\uFEFF') ? 1 : 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && field.ToString().Trim().Length == 0) { field.Clear(); quoted = true; }
            else if (c == ',') EndField();
            else if (c == '\n') EndRow();
            else if (c == '\r') { if (i + 1 >= text.Length || text[i + 1] != '\n') EndRow(); }
            else field.Append(c);
        }
        if (quoted) throw new LedgerException("That file has a quotation mark that is never closed.  Export it again and retry.");
        if (field.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }
}
