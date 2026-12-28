using Apperture.Core.Domain.Procedures;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Abstractions;

/// <summary>
/// Declares a named operator procedure contributed by a module (manifest-time).
/// </summary>
/// <param name="Inputs">
/// What the procedure asks for at launch, normally <c>InputSpecification.For&lt;TInputs&gt;()</c>. Null declares nothing: values are
/// then passed on unchecked with their natural JSON types.
/// </param>
public sealed record ModuleProcedureDeclaration(
    string Id,
    string DisplayName,
    string? Description,
    string? Category,
    ProcedureLaunchKind LaunchKind,
    string TargetDefinitionId,
    InputSpecification? Inputs,
    IReadOnlyList<PermissionDescriptor>? RequiredPermissions = null);
