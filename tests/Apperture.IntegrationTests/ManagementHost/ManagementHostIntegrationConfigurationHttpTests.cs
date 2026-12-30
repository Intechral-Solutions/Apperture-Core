using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apperture.Management.Client;
using Apperture.Persistence.SqlServer;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sample.HelloWorld.Contracts;
using Unisa.CampusNexus.PaymentPlans;
using Xunit;

namespace Apperture.IntegrationTests.ManagementHost;

[Collection(ManagementHostGovernanceCollection.Name)]
public sealed class ManagementHostIntegrationConfigurationHttpTests
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly ManagementHostGovernanceFixture _fixture;

    public ManagementHostIntegrationConfigurationHttpTests(ManagementHostGovernanceFixture fixture) => _fixture = fixture;

    private void AssertSqlAvailable()
    {
        Assert.True(
            _fixture.SqlAvailable,
            $"These tests require a reachable test SQL Server. {SqlServerTestConfiguration.DescribeActiveConfiguration()}");
    }

    [Fact]
    public async Task Get_configuration_declarations_without_auth_returns_401()
    {
        AssertSqlAvailable();
        var client = _fixture.CreateClient();
        var response = await client.GetAsync(
            $"/api/integrations/{ManagementGovernanceTestConstants.SeededIntegrationId}/configuration/declarations");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Get_configuration_declarations_without_integration_read_returns_403()
    {
        AssertSqlAvailable();
        using var client = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalConnectorCatalogReader);
        var response = await client.GetAsync(
            $"/api/integrations/{ManagementGovernanceTestConstants.SeededIntegrationId}/configuration/declarations");
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Get_configuration_declarations_hello_world_returns_optional_settings_and_the_connection_greet_needs()
    {
        AssertSqlAvailable();
        using var client = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationReader);
        var response = await client.GetAsync(
            $"/api/integrations/{ManagementGovernanceTestConstants.SeededIntegrationId}/configuration/declarations");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var dto = await response.Content.ReadFromJsonAsync<IntegrationConfigurationDeclarationsDto>(JsonOptions);
        dto.Should().NotBeNull();
        dto!.ModuleId.Should().Be(ManagementGovernanceTestConstants.HelloWorldModuleId);
        dto.Connections.Should().ContainSingle(c => c.Key == "Db" && c.IsRequired && c.CapabilityLabel == "Relational database");
        dto.Settings.Should().NotBeEmpty();
        dto.Settings.Should().OnlyContain(s => !s.IsRequired);
        dto.Settings.Should().Contain(s => s.Key == HelloWorldDemoSettingKeys.GreetingPrefix);
        dto.Procedures.Single(p => p.ProcedureId == "Sample.HelloWorld.procedures.greet").RequiredConnectionKeys.Should().Equal("Db");
        dto.Procedures.Single(p => p.ProcedureId == "Sample.HelloWorld.procedures.opPing").RequiredConnectionKeys.Should().BeEmpty();
    }

    [Fact]
    public async Task Get_configuration_declarations_unisa_lists_connection_requirements_with_operator_labels()
    {
        AssertSqlAvailable();
        using var creator = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationAuthoringOperator);
        var create = await creator.PostAsJsonAsync("/api/integrations", new
        {
            displayName = $"SDK-6D declarations {Guid.NewGuid():N}"[..28],
            moduleId = "Unisa.CampusNexus.PaymentPlans",
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var integrationId = created.RootElement.GetProperty("id").GetString();
        integrationId.Should().NotBeNullOrWhiteSpace();

        using var reader = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationReader);
        var response = await reader.GetAsync($"/api/integrations/{integrationId}/configuration/declarations");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var dto = await response.Content.ReadFromJsonAsync<IntegrationConfigurationDeclarationsDto>(JsonOptions);
        dto.Should().NotBeNull();
        dto!.ModuleId.Should().Be("Unisa.CampusNexus.PaymentPlans");
        dto.Connections.Should().HaveCount(3);
        dto.Connections.Should().Contain(c =>
            c.Key == UnisaCampusNexusPaymentPlansConstants.SlotCnsApi
            && c.CapabilityKind == "http-api"
            && c.CapabilityLabel == "HTTP API"
            && !string.IsNullOrWhiteSpace(c.TechnicalContractType));
        dto.Connections.Should().OnlyContain(c => c.CapabilityLabel != c.TechnicalContractType);
        dto.Procedures.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Get_configuration_declarations_foreign_module_without_contributor_returns_404()
    {
        AssertSqlAvailable();
        using var client = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationReader);
        var response = await client.GetAsync(
            $"/api/integrations/{ManagementGovernanceTestConstants.SeededIntegrationForeignModuleId}/configuration/declarations");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var json = await response.Content.ReadAsStringAsync();
        json.Should().Contain("no SDK configuration declarations");
    }

    [Fact]
    public async Task Get_procedure_readiness_without_integration_read_returns_403()
    {
        AssertSqlAvailable();
        using var client = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalConnectorCatalogReader);
        var response = await client.GetAsync(
            $"/api/integrations/{ManagementGovernanceTestConstants.SeededIntegrationId}/procedures/Sample.HelloWorld.procedures.greet/readiness");
        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Get_procedure_readiness_unisa_returns_issues_array_when_not_ready()
    {
        AssertSqlAvailable();
        using var creator = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationAuthoringOperator);
        var create = await creator.PostAsJsonAsync("/api/integrations", new
        {
            displayName = $"SDK-6D proc readiness {Guid.NewGuid():N}"[..30],
            moduleId = "Unisa.CampusNexus.PaymentPlans",
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var integrationId = created.RootElement.GetProperty("id").GetString();
        integrationId.Should().NotBeNullOrWhiteSpace();

        using var reader = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationReader);
        var response = await reader.GetAsync(
            $"/api/integrations/{integrationId}/procedures/{UnisaCampusNexusPaymentPlansConstants.ProcedureProcessDailyFiles}/readiness");
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var dto = await response.Content.ReadFromJsonAsync<IntegrationProcedureReadinessDto>(JsonOptions);
        dto.Should().NotBeNull();
        dto!.IsRunnable.Should().BeFalse();
        dto.BlockingIssueCount.Should().BeGreaterThan(0);
        dto.Issues.Should().NotBeEmpty();
        dto.Issues.Should().OnlyContain(i => !string.IsNullOrWhiteSpace(i.Code));
    }

    [Fact]
    public async Task Get_integration_settings_list_returns_module_settings_without_plaintext_secrets()
    {
        AssertSqlAvailable();

        using var authoring = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationAuthoringOperator);
        var create = await authoring.PostAsJsonAsync("/api/integrations", new
        {
            displayName = $"SDK-6D settings list {Guid.NewGuid():N}"[..28],
            moduleId = ManagementGovernanceTestConstants.HelloWorldModuleId,
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var integrationId = created.RootElement.GetProperty("id").GetString();
        integrationId.Should().NotBeNullOrWhiteSpace();

        using var reader = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationReader);
        var listResponse = await reader.GetAsync($"/api/integrations/{integrationId}/settings");
        listResponse.StatusCode.Should().Be(HttpStatusCode.OK);

        var rows = await listResponse.Content.ReadFromJsonAsync<IReadOnlyList<PlatformSettingResolvedDto>>(JsonOptions);
        rows.Should().NotBeNull();
        rows!.Should().NotBeEmpty();
        rows.Should().Contain(r => r.Key == HelloWorldDemoSettingKeys.GreetingPrefix);
        var limits = rows.Where(r => r.Key.StartsWith("timeLimit:", StringComparison.Ordinal)).ToList();
        limits.Should().NotBeEmpty().And.OnlyContain(r => r.IsAdvanced && r.Key.Contains(":Sample.HelloWorld.", StringComparison.Ordinal));
        rows.Except(limits).Should().OnlyContain(
            r => !r.IsAdvanced && r.Key.StartsWith("modules.sample.helloworld.", StringComparison.Ordinal), "another module's settings are not this integration's");

        // Another module's setting is as unknown here as one that does not exist.
        const string foreignKey = "modules.sample.apipolling.pageSize";
        (await reader.GetAsync($"/api/integrations/{integrationId}/settings/{foreignKey}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var set = await authoring.PutAsJsonAsync($"/api/integrations/{integrationId}/settings/{foreignKey}", new { value = "10" });
        set.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await set.Content.ReadAsStringAsync()).Should().Contain("Unknown integration setting key");
        // The module filter answers before the check that a setting has a list of options.
        (await reader.GetAsync($"/api/integrations/{integrationId}/settings/{foreignKey}/options")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await reader.GetAsync($"/api/integrations/{integrationId}/settings/{HelloWorldDemoSettingKeys.GreetingPrefix}/options"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        rows.Where(r => r.IsSensitive).Should().OnlyContain(r => string.IsNullOrEmpty(r.CurrentValue));
    }

    [Theory]
    [InlineData("Sample.ApiPolling", "modules.sample.apipolling.pageSize", "0", "must be 1 or more")]
    [InlineData("Sample.ApiPolling", "modules.sample.apipolling.pageSize", "ten", "must be a whole number")]
    [InlineData(ManagementGovernanceTestConstants.HelloWorldModuleId, HelloWorldDemoSettingKeys.EmitNotificationOnComplete, "perhaps", "must be true or false")]
    public async Task A_setting_value_that_breaks_a_rule_returns_400_and_saves_and_audits_nothing(string moduleId, string key, string value, string reason)
    {
        AssertSqlAvailable();
        using var client = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationAuthoringOperator);
        var create = await client.PostAsJsonAsync("/api/integrations", new { displayName = $"Settings {Guid.NewGuid():N}"[..28], moduleId });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var integrationId = created.RootElement.GetProperty("id").GetString()!;
        var before = await CountRowsAsync(integrationId);

        var set = await client.PutAsJsonAsync($"/api/integrations/{integrationId}/settings/{key}", new { value });

        set.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await set.Content.ReadAsStringAsync()).Should().Contain(reason);
        (await CountRowsAsync(integrationId)).Should().Be(before);
    }

    [Fact]
    public async Task Greet_without_a_database_is_refused_before_a_run_exists_and_the_ping_starts()
    {
        AssertSqlAvailable();
        using var author = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalIntegrationAuthoringOperator);
        var create = await author.PostAsJsonAsync("/api/integrations", new
        {
            displayName = $"No database {Guid.NewGuid():N}"[..28], moduleId = ManagementGovernanceTestConstants.HelloWorldModuleId,
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created);
        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var integrationId = created.RootElement.GetProperty("id").GetString()!;
        await using var scope = _fixture.Factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        await db.Integrations.Where(i => i.Id == integrationId)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.State, (int)Apperture.Core.Domain.Integration.IntegrationState.Active));

        using var launcher = _fixture.CreateAuthenticatedClient(ManagementGovernanceTestConstants.ExternalProcedureLauncher);
        var greet = await launcher.PostAsJsonAsync(
            $"/api/integrations/{integrationId}/procedures/Sample.HelloWorld.procedures.greet/launch", new { parameters = new { name = "Ada" } });
        greet.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await greet.Content.ReadAsStringAsync()).Should().Contain("integration_hard_blocked");
        (await db.OperationRuns.CountAsync(r => r.IntegrationId == integrationId)).Should().Be(0);

        var ping = await launcher.PostAsJsonAsync(
            $"/api/integrations/{integrationId}/procedures/Sample.HelloWorld.procedures.opPing/launch", new { parameters = new { message = "hi" } });
        ping.StatusCode.Should().Be(HttpStatusCode.Accepted, await ping.Content.ReadAsStringAsync());
    }

    private async Task<(int Settings, int SettingAudits)> CountRowsAsync(string integrationId)
    {
        await using var scope = _fixture.Factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        return (await db.PlatformSettingValues.CountAsync(v => v.ScopeId == integrationId),
            await db.AuditLogs.CountAsync(a => a.Action.StartsWith("integration.settings.")));
    }
}
