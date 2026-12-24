namespace SRLab.HandRecovery;

internal sealed class HandRecoveryResult
{
    public HandRecoveryStatus Status { get; set; }
    public string Error { get; set; } = string.Empty;
}
