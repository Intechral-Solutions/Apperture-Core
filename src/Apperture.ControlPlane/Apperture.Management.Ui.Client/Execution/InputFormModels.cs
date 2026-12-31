using System.Text.Json;
using Apperture.Management.Client;
using Apperture.Management.Ui.Forms;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Management.Ui.Client.Execution;

/// <summary>Turns what the Management API returns into the state of a form.</summary>
public static class InputFormModels
{
    /// <summary>Null when the procedure asks for nothing and nothing is saved that would have to be taken away.</summary>
    public static InputFormModel? For(IntegrationProcedureDetailDto procedure, IReadOnlyDictionary<string, JsonElement>? saved = null)
    {
        var inputs = procedure.Inputs ?? (saved is { Count: > 0 } ? new InputSpecification(procedure.Id, 1, []) : null);
        return inputs is null
            ? null
            : new InputFormModel(
                inputs,
                procedure.StartingValues.ToDictionary(v => v.Key, v => new InputStartingValue(v.Value.Value, v.Value.Source, v.Value.Problem), StringComparer.Ordinal),
                saved);
    }

    /// <summary>Null when the operation asks for nothing.</summary>
    public static InputFormModel? For(OperationDefinitionDto operation) =>
        operation.Inputs is null ? null : new InputFormModel(operation.Inputs);

    /// <summary>The fields of a connection, with what is stored for one that exists.</summary>
    /// <param name="config">The stored values. None of them is a secret.</param>
    /// <param name="storedSecrets">The secret fields that have a value. The values themselves never reach the browser.</param>
    public static InputFormModel For(
        ConnectorDefinitionCatalogDto connector,
        IReadOnlyDictionary<string, string>? config = null,
        IEnumerable<string>? storedSecrets = null)
    {
        var fields = connector.Fields.Select(AsInput).ToList();
        var saved = config?
            .Where(c => c.Value is not null && fields.Any(f => f.Name == c.Key && f.Type != InputType.Secret))
            .ToDictionary(c => c.Key, c => JsonSerializer.SerializeToElement(fields.Any(f => f.Name == c.Key && f.Type == InputType.YesNo) ? YesNo(c.Value) : c.Value), StringComparer.Ordinal);
        return new InputFormModel(new InputSpecification(connector.Id, 1, fields), saved: saved, storedSecrets: storedSecrets);
    }

    /// <summary>Connections were saved with 1 and 0 as well, and the server reads them the same way.</summary>
    private static string YesNo(string stored) => stored.Trim() switch { "1" => "true", "0" => "false", _ => stored };

    private static InputField AsInput(ConnectionFieldCatalogDto field) =>
        field.Input ?? new InputField
        {
            Name = field.Key,
            Type = field.IsSecret ? InputType.Secret : InputType.Text,
            Label = field.DisplayName,
            Help = field.Description,
            Required = field.IsRequired,
        };
}
