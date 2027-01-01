namespace SmartLedger.Core;

/// <summary>A link where a customer can pay online.  It goes to a payment company you choose, and Smart Ledger never sees what happens there.</summary>
public static class PayLinks
{
    /// <summary>Checks a pasted link, so a customer is never sent somewhere broken or unsafe.</summary>
    public static string Check(string link)
    {
        link = link.Trim();
        if (link == "") return "";
        if (link.Length > 500) throw new LedgerException("That payment link is too long.  Use 500 characters or fewer.");
        if (link.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)) || !Uri.TryCreate(link, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.UserInfo != "" || !url.Host.Contains('.'))
            throw new LedgerException("That isn't a payment link.  Copy the whole address from your payment company.  It starts with https://.");
        return link;
    }

    /// <summary>Which link an invoice shows: its own, none when it's blank, or the usual one when it has no say.</summary>
    public static string For(string? own, string usual) => own ?? usual;

    /// <summary>Adds the link to an email, right after the sentence that says what's owed.</summary>
    public static string AddTo(string body, string link)
    {
        if (link == "" || body.Contains(link, StringComparison.Ordinal)) return body;
        var parts = body.ReplaceLineEndings("\n").Split("\n\n").ToList();
        parts.Insert(Math.Min(2, parts.Count), $"Pay online: {link}");
        return string.Join("\n\n", parts);
    }
}
