namespace SRLab.HandRecovery;

internal sealed class HandRecoveryResult
{
    internal const byte StatusOk = 1;
    internal const byte StatusRejected = 2;

    public byte Status { get; set; }
    public int DetachedOperations { get; set; }
    public string Error { get; set; } = string.Empty;
}
