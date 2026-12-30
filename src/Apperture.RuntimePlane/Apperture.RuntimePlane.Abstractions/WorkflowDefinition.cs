using Apperture.Shared.Kernel;

namespace Apperture.RuntimePlane.Abstractions;

public sealed record WorkflowDefinition(
    WorkflowDefinitionId Id,
    string Name,
    string ModuleId,
    IReadOnlyList<string> StepNames,
    WorkflowCategory Category = WorkflowCategory.Command,
    IReadOnlyList<PermissionDescriptor>? RequiredPermissions = null)
{
    /// <summary>
    /// How long each step may run, by step name. A step that is not listed gets the worker's default. An operator can set another limit for
    /// an integration.
    /// </summary>
    public IReadOnlyDictionary<string, TimeSpan> StepTimeLimits { get; init; } = new Dictionary<string, TimeSpan>();
}

public enum WorkflowCategory
{
    Query,
    Command
}
