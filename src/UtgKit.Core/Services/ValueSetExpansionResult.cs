namespace UtgKit.Core.Services;

public sealed record ValueSetExpansionResult(
    bool WasGenerated,
    string? Source,
    bool IsSubset)
{
    public static ValueSetExpansionResult NotGenerated { get; } = new(false, null, false);
}
