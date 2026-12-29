using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Operations;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

public sealed class OperationDefinitionQueryServiceTests
{
    [Fact]
    public async Task ListAsync_FiltersOutUnauthorizedDefinitions()
    {
        var defs = new[]
        {
            new OperationDefinition(new OperationId("op-1"), "One", "Module.A", OperationCategory.Command, null, Array.Empty<PermissionDescriptor>()),
            new OperationDefinition(new OperationId("op-2"), "Two", "Module.B", OperationCategory.Command, null, Array.Empty<PermissionDescriptor>())
        };
        var service = new OperationDefinitionQueryService(
            new StubRegistry(defs),
            new StubReadAuthz(deniedIds: new[] { "op-2" }),
            new StubStartAuthz(deniedIds: Array.Empty<string>()));

        var list = await service.ListAsync();

        list.Should().HaveCount(1);
        list[0].OperationDefinitionId.Should().Be("op-1");
    }

    [Fact]
    public async Task GetAsync_MapsCanStartAndInputSchema()
    {
        var inputs = new InputSpecification("test", 1,
        [
            new InputField { Name = "name", Type = InputType.Text, Label = "Name", Required = true },
            new InputField { Name = "due", Type = InputType.Date, Help = "The last day.", Default = new DateOnly(2026, 1, 31) },
            new InputField { Name = "retryOf", Type = InputType.Text, PlatformSupplied = true },
        ]);
        var def = new OperationDefinition(new OperationId("op-1"), "One", "Module.A", OperationCategory.Command, inputs, Array.Empty<PermissionDescriptor>());
        var service = new OperationDefinitionQueryService(
            new StubRegistry(new[] { def }),
            new StubReadAuthz(Array.Empty<string>()),
            new StubStartAuthz(deniedIds: new[] { "op-1" }));

        var dto = await service.GetAsync(new OperationId("op-1"));

        dto.Should().NotBeNull();
        dto!.CanStart.Should().BeFalse();
        dto.InputSchema.Should().NotBeNull();
        dto.InputSchema!.Fields.Select(f => f.Key).Should().Equal(["name", "due"], "Apperture supplies the third value itself");
        dto.InputSchema.Fields[0].Should().Match<OperationInputFieldDto>(f => f.Required && f.Type == "string" && f.Label == "Name");
        dto.InputSchema.Fields[1].Should().Match<OperationInputFieldDto>(f => !f.Required && f.Type == "date" && f.DefaultValue == "2026-01-31");
        dto.InputSchema.Fields[1].HelpText.Should().Be("The last day. Format: yyyy-MM-dd, such as 2026-01-31.");
    }

    [Fact]
    public async Task ListAsync_ReadVisibleButNotStartable_DefinitionStillReturnedWithCanStartFalse()
    {
        var def = new OperationDefinition(new OperationId("op-1"), "One", "Module.A", OperationCategory.Command, null, Array.Empty<PermissionDescriptor>());
        var service = new OperationDefinitionQueryService(
            new StubRegistry(new[] { def }),
            new StubReadAuthz(Array.Empty<string>()),
            new StubStartAuthz(deniedIds: new[] { "op-1" }));

        var list = await service.ListAsync();

        list.Should().ContainSingle();
        list[0].OperationDefinitionId.Should().Be("op-1");
        list[0].CanStart.Should().BeFalse();
    }

    private sealed class StubRegistry : IOperationRegistryService
    {
        private readonly IReadOnlyList<OperationDefinition> _defs;
        public StubRegistry(IReadOnlyList<OperationDefinition> defs) => _defs = defs;
        public ValueTask<IReadOnlyList<OperationDefinition>> ListAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_defs);
        public ValueTask<OperationDefinition?> GetOperationAsync(OperationId operationId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(_defs.FirstOrDefault(x => x.Id == operationId));
        public ValueTask<IReadOnlyList<OperationDefinition>> GetByModuleAsync(string moduleId, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<IReadOnlyList<OperationDefinition>>(_defs.Where(x => x.ModuleId == moduleId).ToList());
        public ValueTask RegisterAsync(OperationDefinition definition, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }

    private sealed class StubReadAuthz : IOperationDefinitionReadAuthorizationService
    {
        private readonly HashSet<string> _denied;
        public StubReadAuthz(IEnumerable<string> deniedIds) => _denied = new HashSet<string>(deniedIds, StringComparer.Ordinal);
        public ValueTask EnsureCanReadDefinitionAsync(OperationId operationId, CancellationToken cancellationToken = default)
        {
            if (_denied.Contains(operationId.Value))
                throw new UnauthorizedAccessException("deny");
            return ValueTask.CompletedTask;
        }
    }

    private sealed class StubStartAuthz : IOperationStartAuthorizationService
    {
        private readonly HashSet<string> _denied;
        public StubStartAuthz(IEnumerable<string> deniedIds) => _denied = new HashSet<string>(deniedIds, StringComparer.Ordinal);
        public ValueTask EnsureCanStartOperationAsync(OperationId operationId, CancellationToken cancellationToken = default)
        {
            if (_denied.Contains(operationId.Value))
                throw new UnauthorizedAccessException("deny");
            return ValueTask.CompletedTask;
        }
    }
}

