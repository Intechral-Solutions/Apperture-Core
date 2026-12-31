using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;

namespace Apperture.ControlPlane.Security;

public sealed class OperationDefinitionQueryService : IOperationDefinitionQueryService
{
    private readonly IOperationRegistryService _operations;
    private readonly IOperationDefinitionReadAuthorizationService _readAuthz;
    private readonly IOperationStartAuthorizationService _startAuthz;

    public OperationDefinitionQueryService(
        IOperationRegistryService operations,
        IOperationDefinitionReadAuthorizationService readAuthz,
        IOperationStartAuthorizationService startAuthz)
    {
        _operations = operations;
        _readAuthz = readAuthz;
        _startAuthz = startAuthz;
    }

    public async ValueTask<IReadOnlyList<OperationDefinitionDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var all = await _operations.ListAsync(cancellationToken);
        var result = new List<OperationDefinitionDto>(all.Count);
        foreach (var definition in all)
        {
            try
            {
                await _readAuthz.EnsureCanReadDefinitionAsync(definition.Id, cancellationToken);
                result.Add(await ToDtoAsync(definition, cancellationToken));
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
        }

        return result;
    }

    public async ValueTask<OperationDefinitionDto?> GetAsync(OperationId operationDefinitionId, CancellationToken cancellationToken = default)
    {
        var definition = await _operations.GetOperationAsync(operationDefinitionId, cancellationToken);
        if (definition is null)
            return null;

        await _readAuthz.EnsureCanReadDefinitionAsync(operationDefinitionId, cancellationToken);
        return await ToDtoAsync(definition, cancellationToken);
    }

    private async ValueTask<OperationDefinitionDto> ToDtoAsync(OperationDefinition definition, CancellationToken cancellationToken)
    {
        var canStart = true;
        try
        {
            await _startAuthz.EnsureCanStartOperationAsync(definition.Id, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            canStart = false;
        }

        return new OperationDefinitionDto(
            OperationDefinitionId: definition.Id.Value,
            ModuleId: definition.ModuleId,
            InvariantName: definition.Name,
            DisplayName: definition.Name,
            Description: null,
            Category: definition.Category.ToString(),
            CanStart: canStart,
            Inputs: definition.Inputs.AskedOfOperator());
    }
}
