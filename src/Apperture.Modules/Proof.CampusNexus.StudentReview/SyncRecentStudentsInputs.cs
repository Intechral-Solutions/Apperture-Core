using Apperture.Shared.Kernel.Inputs;

namespace Proof.CampusNexus.StudentReview;

/// <summary>What the Sync recent CNS students procedure asks for. A blank value means its default.</summary>
[InputSpec("Proof.CampusNexus.StudentReview.syncRecentStudents")]
public sealed class SyncRecentStudentsInputs
{
    [Input(Label = "OData entity set", Help = "Default Students. Confirm against tenant $metadata.")]
    public string? EntitySet { get; init; }

    [Input(Name = "odataOrderBy", Label = "$orderby", Help = "Default LastModifiedDateTime desc")]
    public string? ODataOrderBy { get; init; }

    [Input(Name = "odataTop", Label = "$top", Help = "Default 10 (max 100)")]
    [InputRange(1, MaxTop)]
    public int ODataTop { get; init; } = ProofStudentReviewODataQuery.DefaultTop;

    [Input(Name = "odataSelect", Label = "$select", Help = "Comma-separated fields; defaults to Id,StudentNumber,FirstName,LastName,CreatedDateTime,LastModifiedDateTime")]
    public string? ODataSelect { get; init; }

    internal const int MaxTop = 100;
}
