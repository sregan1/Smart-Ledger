namespace SmartLedger.Data;

/// <summary>What's known about newer versions.  Kept outside the books because it belongs to this computer.</summary>
public class UpdateCheck
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public bool IsOn { get; set; } = true;
    /// <summary>Such as 0.4.0.  Empty until the first check.</summary>
    public string Latest { get; set; } = "";
    /// <summary>What changed, one per line.</summary>
    public string Notes { get; set; } = "";
    public DateTime? CheckedAt { get; set; }
}
