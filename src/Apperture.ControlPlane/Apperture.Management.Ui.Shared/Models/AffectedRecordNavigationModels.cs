namespace Apperture.Management.Ui.Shared.Models;

/// <summary>
/// URL-derived affected-record focus request for Run Detail (UIX-3).
/// </summary>
public sealed record AffectedRecordAnchor(
    string? OperationGroupId = null,
    string? OperationItemId = null,
    string? SearchQuery = null)
{
    public static AffectedRecordAnchor Empty { get; } = new();

    public bool HasGroup => !string.IsNullOrWhiteSpace(OperationGroupId);
    public bool HasItem => !string.IsNullOrWhiteSpace(OperationItemId);
    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchQuery);
    public bool IsEmpty => !HasGroup && !HasItem && !HasSearch;
}
