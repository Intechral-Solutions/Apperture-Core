using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Domain.Procedures;

/// <summary>
/// Module-declared operator procedure (stable id, launch target, launch inputs).
/// </summary>
public sealed record ProcedureDefinition(
    string Id,
    string ModuleId,
    string DisplayName,
    string? Description,
    string? Category,
    ProcedureLaunchKind LaunchKind,
    string TargetDefinitionId,
    InputSpecification? Inputs,
    IReadOnlyList<PermissionDescriptor>? RequiredPermissions);
