using FluentAssertions;
using Sample.ApiPolling;
using Sample.ApiPolling.Contracts;
using Xunit;

namespace Apperture.UnitTests.Sample.ApiPolling;

public sealed class ApiPollingModuleContractTests
{
    [Fact]
    public void Manifest_declares_four_sync_signals_and_poll_procedure()
    {
        var module = new ApiPollingModule();
        var manifest = module.GetManifest();

        manifest.Id.Should().Be("Sample.ApiPolling");
        var signals = manifest.Signals.Should().NotBeNull().And.Subject!;
        signals.Select(s => s.Name).Should().BeEquivalentTo(
            "sync.completed",
            "sync.completed.with.changes",
            "sync.completed.with.errors",
            "sync.failed");

        foreach (var signal in signals)
        {
            signal.ResolvedRequiredDataProperties.Should().Contain(
            [
                "snapshotId", "operationGroupId", "totalRecords", "newCount", "updatedCount",
                "unchangedCount", "deletedCount", "succeededCount", "failedCount", "skippedCount", "status",
            ]);
        }

        var procedure = manifest.Procedures.Should().NotBeNull().And.ContainSingle().Subject;
        procedure.Id.Should().Be("Sample.ApiPolling.procedures.poll");
        procedure.Inputs!.Fields.Where(f => !f.PlatformSupplied).Select(f => f.Name).Should().Equal("snapshotId", "resetState", "strictMode", "failOnRecordError", "includeDeleted", "pageSize", "maxRecordsPerSync");
        procedure.TargetDefinitionId.Should().Be(ApiPollingModule.DefinitionId.Value);
    }

    [Fact]
    public void Settings_contributor_registers_five_keys_with_defaults()
    {
        var module = new ApiPollingModule();
        var settings = module.GetIntegrationConfiguration().Settings.Fields;

        settings.Select(s => s.Name).Should().BeEquivalentTo(
            ApiPollingSettingKeys.PageSize,
            ApiPollingSettingKeys.MaxRecordsPerSync,
            ApiPollingSettingKeys.IncludeDeleted,
            ApiPollingSettingKeys.FailOnRecordError,
            ApiPollingSettingKeys.StrictModeDefault);

        settings.Should().OnlyContain(s => !s.Required);

        settings.Single(s => s.Name == ApiPollingSettingKeys.PageSize).Default
            .Should().Be((long)ApiPollingSettingDefaults.PageSize);
        settings.Single(s => s.Name == ApiPollingSettingKeys.MaxRecordsPerSync).Default
            .Should().Be((long)ApiPollingSettingDefaults.MaxRecordsPerSync);
        settings.Single(s => s.Name == ApiPollingSettingKeys.IncludeDeleted).Default
            .Should().Be(ApiPollingSettingDefaults.IncludeDeleted);
        settings.Single(s => s.Name == ApiPollingSettingKeys.FailOnRecordError).Default
            .Should().Be(ApiPollingSettingDefaults.FailOnRecordError);
        settings.Single(s => s.Name == ApiPollingSettingKeys.StrictModeDefault).Default
            .Should().Be(ApiPollingSettingDefaults.StrictModeDefault);
    }

    [Fact]
    public void Configuration_contributor_declares_directory_api_connection()
    {
        var module = new ApiPollingModule();
        var connections = module.GetIntegrationConfiguration().Connections;

        connections.Should().ContainSingle(c => c.Name == ApiPollingConnectionKeys.DirectoryApi);
        connections.Single(c => c.Name == ApiPollingConnectionKeys.DirectoryApi).Required.Should().BeTrue();
        connections.Single(c => c.Name == ApiPollingConnectionKeys.DirectoryApi).ContractType
            .Should().Be(typeof(ISampleDirectoryApiClient).FullName);
    }

    [Fact]
    public void Store_and_client_abstractions_can_be_swapped()
    {
        var store = new InMemoryApiPollingStateStore();
        var client = new EmbeddedSampleDirectoryApiClient();
        var module = new ApiPollingModule(store, client);
        module.StateStore.Should().BeSameAs(store);
        module.ApiClient.Should().BeSameAs(client);
    }
}
