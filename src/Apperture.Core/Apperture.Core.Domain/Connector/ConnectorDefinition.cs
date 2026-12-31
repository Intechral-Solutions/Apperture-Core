using Apperture.Core.Domain.Governance;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Core.Domain.Connector;

/// <summary>
/// Declares a connector kind: required inputs, resolution contract, and connection-field metadata for operators.
/// Platform or module-provided. Governed resource type.
/// </summary>
public sealed record ConnectorDefinition(
    ConnectorDefinitionId Id,
    string Name,
    string? ModuleId,
    IReadOnlyDictionary<string, string> RequiredInputSchema) : IConnectorDefinition
{
    /// <summary>Human-readable detail for catalog and docs.</summary>
    public string? Description { get; init; }

    /// <summary>Config vs secret field hints for connection authoring (metadata only).</summary>
    public IReadOnlyList<ConnectionFieldDescriptor> ConnectionFields { get; init; } =
        Array.Empty<ConnectionFieldDescriptor>();

    /// <summary>Optional flags (e.g. future gateway/broker labeling).</summary>
    public ConnectorCapabilities Capabilities { get; init; } = ConnectorCapabilities.None;

    /// <summary>
    /// Refuses a definition whose fields cannot be shown on a form, when it is registered. Otherwise the one faulty connector
    /// would make the whole list unreadable for operators.
    /// </summary>
    /// <exception cref="InputSpecificationException">Names every fault.</exception>
    public void EnsureFieldsAreUsable()
    {
        // A connection stores each value as one text that resolvers use as it is.
        var structured = ConnectionFields.Where(f => !f.IsSecret && f.Type.IsStructured())
            .Select(f => new InputProblem(f.Key, $"Input '{f.Key}' holds several values, which a connection does not support."))
            .ToList();
        if (structured.Count > 0)
            throw new InputSpecificationException($"The connector '{Id.Value}' is faulty. " + string.Join(" ", structured.Select(p => p.Message)), structured);
        new InputSpecification(Id.Value, 1, ConnectionFields.Select(f => f.ToInput(required: false))).ThrowIfFaulty();
    }

    /// <summary>
    /// Returns the resource identity for authorization.
    /// </summary>
    public IGovernedResourceIdentity GetIdentity() =>
        new Governance.GovernedResourceIdentity(
            ResourceTypeConstants.ConnectorDefinition,
            Id.Value,
            ModuleId is not null ? $"module:{ModuleId}" : null,
            null);
}
