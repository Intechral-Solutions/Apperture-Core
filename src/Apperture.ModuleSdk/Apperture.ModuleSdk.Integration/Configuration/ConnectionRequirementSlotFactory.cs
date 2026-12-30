using Apperture.ModuleSdk.Abstractions;

namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>The slot that a declared connection fills.</summary>
public sealed record ConnectionRequirementSlot(string ModuleId, string SlotName, string ContractType) : ICapabilitySlot;

public static class ConnectionRequirementSlotFactory
{
    public static IReadOnlyList<ICapabilitySlot> ToCapabilitySlots(string moduleId, IEnumerable<ConnectionRequirement> connections)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(connections);

        return connections
            .Select(c => (ICapabilitySlot)new ConnectionRequirementSlot(moduleId, c.Name, c.ContractType))
            .ToList();
    }
}
