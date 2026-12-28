using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;

namespace Apperture.ControlPlane.Security;

/// <summary>What the catalog says about a permission a check asks for.</summary>
/// <param name="Identity">The identity the catalog registered.</param>
/// <param name="Sensitivity">The most sensitive classification among the matching definitions.</param>
/// <param name="RequiresStepUp">True when any matching definition needs step-up.</param>
internal sealed record PermissionCatalogFacts(PermissionDescriptor Identity, PermissionSensitivity Sensitivity, bool RequiresStepUp);

/// <summary>
/// Finds the catalog's definition of a permission a check asks for. A definition is registered once, at the scope it is granted
/// at; a check often names the scope of the resource in hand (a connection's own scope, a module). So the action and the resource
/// type decide, ignoring case as the evaluator does, and never the scope. When several definitions match, the strictest answer
/// of each kind is used, so a flag or a classification cannot be escaped by asking for another scope.
/// </summary>
internal static class PermissionDefinitionLookup
{
    public static PermissionCatalogFacts? Find(IResourceDescriptorRegistry registry, PermissionDescriptor permission)
    {
        PermissionDescriptor? identity = null;
        var exact = false;
        PermissionSensitivity sensitivity = default;
        var requiresStepUp = false;

        foreach (var definition in registry.GetPermissionDefinitions())
        {
            if (!Matches(definition.Identity, permission))
                continue;

            if (identity is null || (!exact && definition.Identity == permission))
            {
                identity = definition.Identity;
                exact = definition.Identity == permission;
            }

            if (definition.Sensitivity > sensitivity)
                sensitivity = definition.Sensitivity;
            requiresStepUp |= definition.RequiresStepUp;
        }

        return identity is null ? null : new PermissionCatalogFacts(identity, sensitivity, requiresStepUp);
    }

    /// <summary>A side that names no resource matches every resource type of the action.</summary>
    private static bool Matches(PermissionDescriptor defined, PermissionDescriptor asked) =>
        string.Equals(defined.Action, asked.Action, StringComparison.OrdinalIgnoreCase)
        && (defined.Resource is null
            || asked.Resource is null
            || string.Equals(defined.Resource.ResourceType, asked.Resource.ResourceType, StringComparison.OrdinalIgnoreCase));
}
