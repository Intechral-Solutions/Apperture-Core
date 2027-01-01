namespace Apperture.Persistence.SqlServer;

public sealed class WorkflowStepInstanceEntity : IStepAttempt
{
    public string WorkflowInstanceId { get; set; } = "";
    public string StepName { get; set; } = "";
    public int Attempt { get; set; }
    public string Status { get; set; } = "";
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? Error { get; set; }
    public string? Decision { get; set; }
    public string? DecidedBy { get; set; }

    /// <summary>What the step saved for later steps, as JSON. Null when it saved nothing or did not complete.</summary>
    public string? SavedDataJson { get; set; }

    /// <summary>The short summary of what the step returned, when it may be shown.</summary>
    public string? ResultSummary { get; set; }
}
