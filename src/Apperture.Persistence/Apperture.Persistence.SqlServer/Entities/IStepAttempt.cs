namespace Apperture.Persistence.SqlServer;

/// <summary>One attempt at a step of a workflow run or of an operation run.</summary>
public interface IStepAttempt
{
    string StepName { get; }
    int Attempt { get; }
    string Status { get; set; }
    DateTimeOffset? EndedAt { get; set; }
    string? Error { get; set; }

    /// <summary>What an operator decided about this interrupted attempt (<c>StepDecisionNames</c>). Null while nobody decided.</summary>
    string? Decision { get; set; }

    /// <summary>Who decided.</summary>
    string? DecidedBy { get; set; }
}
