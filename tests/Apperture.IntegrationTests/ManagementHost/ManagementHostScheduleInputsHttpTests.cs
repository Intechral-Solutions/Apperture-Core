using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Domain.Identity;
using Apperture.Core.Domain.ResourceContexts;
using Apperture.Persistence.SqlServer;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Apperture.IntegrationTests.ManagementHost;

/// <summary>
/// Schedules with a procedure and inputs through the real host: what is refused, that a refusal leaves no trace, and which actions
/// need permission to start the procedure besides permission to manage schedules.
/// </summary>
[Collection(ManagementHostGovernanceCollection.Name)]
public sealed class ManagementHostScheduleInputsHttpTests(ManagementHostGovernanceFixture fixture)
{
    private const string Greet = "Sample.HelloWorld.procedures.greet";
    private const string Emit = "modules.sample.helloworld.demo.emitNotificationOnComplete";

    /// <summary>May manage schedules and may start Hello World's procedures.</summary>
    private const string Scheduler = "test-governance-schedule-launcher";

    /// <summary>May manage schedules only.</summary>
    private const string ManagerOnly = ManagementGovernanceTestConstants.ExternalIntegrationScheduleOperator;

    [Fact]
    public async Task A_schedule_keeps_what_was_entered_and_shows_it_again()
    {
        var integrationId = await NewIntegrationAsync();
        using var client = await SchedulerAsync();

        var id = await CreateAsync(client, integrationId, new { name = "Ada" });

        using var detail = await JsonAsync(await client.GetAsync($"/api/schedules/{id}"));
        detail.RootElement.GetProperty("procedureId").GetString().Should().Be(Greet);
        detail.RootElement.GetProperty("inputs").EnumerateObject().Select(p => (p.Name, p.Value.ToString())).Should().Equal(("name", "Ada"));
    }

    [Theory]
    [InlineData("""{}""", "name is required")]
    [InlineData("""{"name":5}""", "must be text")]
    [InlineData("""{"name":"Ada","simulateFailure":"perhaps"}""", "must be true or false")]
    [InlineData("""{"name":"Ada","nmae":"x"}""", "nmae")]
    public async Task A_schedule_whose_inputs_do_not_fit_is_refused_and_leaves_no_trace(string inputs, string reason)
    {
        var integrationId = await NewIntegrationAsync();
        using var client = await SchedulerAsync();
        var id = await CreateAsync(client, integrationId, new { name = "Ada" });
        var before = await SnapshotAsync(integrationId);
        var body = JsonSerializer.Deserialize<JsonElement>(inputs);

        var create = await client.PostAsJsonAsync($"/api/integrations/{integrationId}/schedules", Body(body));
        var createElsewhere = await client.PostAsJsonAsync("/api/schedules", new
        {
            integrationId, name = "Nightly", recurrenceExpression = "0 0 * * *", timeZone = "UTC", procedureId = Greet, inputs = body,
        });
        // A change names only what it changes, so a required value is left out by removing it.
        var changed = inputs == "{}" ? JsonSerializer.Deserialize<JsonElement>("""{"name":null}""") : body;
        var change = await client.PatchAsJsonAsync($"/api/schedules/{id}", new { inputs = changed });

        foreach (var response in new[] { create, createElsewhere, change })
        {
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest, text);
            text.Should().Contain(reason);
        }

        (await SnapshotAsync(integrationId)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Without_permission_to_start_the_procedure_a_schedule_cannot_be_created_given_other_inputs_or_turned_on()
    {
        var integrationId = await NewIntegrationAsync();
        using var scheduler = await SchedulerAsync();
        var id = await CreateAsync(scheduler, integrationId, new { name = "Ada" }, enabled: false);
        var old = await OldScheduleAsync(integrationId);
        var before = await SnapshotAsync(integrationId);
        using var manager = fixture.CreateAuthenticatedClient(ManagerOnly);

        var refused = new[]
        {
            await manager.PostAsJsonAsync($"/api/integrations/{integrationId}/schedules", Body(new { name = "Ada" })),
            await manager.PostAsJsonAsync("/api/schedules", new
            {
                integrationId, name = "Nightly", recurrenceExpression = "0 0 * * *", timeZone = "UTC", procedureId = Greet, inputs = new { name = "Ada" },
            }),
            await manager.PatchAsJsonAsync($"/api/schedules/{old}", new { procedureId = Greet, inputs = new { name = "Ada" } }),
            await manager.PatchAsJsonAsync($"/api/schedules/{id}", new { inputs = new { name = "Bob" } }),
            await manager.PatchAsJsonAsync($"/api/schedules/{id}", new { enabled = true }),
            await manager.PostAsync($"/api/schedules/{id}/enable", null),
        };

        foreach (var response in refused)
        {
            var text = await response.Content.ReadAsStringAsync();
            response.StatusCode.Should().Be(HttpStatusCode.Forbidden, text);
            text.Should().Contain("You need permission to start this procedure");
        }

        (await SnapshotAsync(integrationId)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Permission_to_manage_schedules_is_enough_to_rename_retime_turn_off_and_delete_one()
    {
        var integrationId = await NewIntegrationAsync();
        using var scheduler = await SchedulerAsync();
        var id = await CreateAsync(scheduler, integrationId, new { name = "Ada" });
        using var manager = fixture.CreateAuthenticatedClient(ManagerOnly);

        (await manager.PatchAsJsonAsync($"/api/schedules/{id}", new { name = "Renamed", recurrenceExpression = "5 4 * * *" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await manager.PostAsync($"/api/schedules/{id}/disable", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await manager.DeleteAsync($"/api/schedules/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Someone_who_may_do_both_can_turn_a_schedule_on_and_change_its_inputs()
    {
        var integrationId = await NewIntegrationAsync();
        using var client = await SchedulerAsync();
        var id = await CreateAsync(client, integrationId, new { name = "Ada" }, enabled: false);

        (await client.PatchAsJsonAsync($"/api/schedules/{id}", new { inputs = new { name = "Bob" } })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsync($"/api/schedules/{id}/enable", null)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var detail = await JsonAsync(await client.GetAsync($"/api/schedules/{id}"));
        detail.RootElement.GetProperty("enabled").GetBoolean().Should().BeTrue();
        detail.RootElement.GetProperty("inputs").GetProperty("name").GetString().Should().Be("Bob");
    }

    /// <summary>The form opens with the saved setting. Sent with only what was typed, the run says where every value came from.</summary>
    [Fact]
    public async Task A_run_shows_which_values_were_entered_which_came_from_a_setting_and_which_are_defaults()
    {
        var integrationId = await NewIntegrationAsync();
        await SaveSettingAsync(integrationId, Emit, "false");
        using var client = await SchedulerAsync();

        using var form = await JsonAsync(await client.GetAsync($"/api/integrations/{integrationId}/procedures/{Greet}"));
        var start = form.RootElement.GetProperty("startingValues").GetProperty("emitDemoPlatformEvent");
        start.GetProperty("value").GetBoolean().Should().BeFalse();
        start.GetProperty("source").GetString().Should().Be(InputSources.Setting);

        var sources = await LaunchAsync(new Dictionary<string, object?> { ["name"] = "Ada" });
        sources["name"].Should().Be(("Ada", InputSources.Entered));
        sources["emitDemoPlatformEvent"].Should().Be(("false", InputSources.Setting));
        sources["simulateFailure"].Source.Should().Be(InputSources.Default);

        var entered = await LaunchAsync(new Dictionary<string, object?> { ["name"] = "Ada", ["emitDemoPlatformEvent"] = true });
        entered["emitDemoPlatformEvent"].Should().Be(("true", InputSources.Entered));

        async Task<Dictionary<string, (string Value, string Source)>> LaunchAsync(Dictionary<string, object?> parameters)
        {
            var launch = await client.PostAsJsonAsync($"/api/integrations/{integrationId}/procedures/{Greet}/launch", new { parameters });
            launch.StatusCode.Should().Be(HttpStatusCode.Accepted, await launch.Content.ReadAsStringAsync());
            using var started = await JsonAsync(launch);
            using var run = await JsonAsync(await client.GetAsync($"/api/runs/{started.RootElement.GetProperty("runId").GetString()}"));
            return run.RootElement.GetProperty("inputs").EnumerateArray().ToDictionary(
                i => i.GetProperty("name").GetString()!, i => (i.GetProperty("value").GetString()!, i.GetProperty("source").GetString()!));
        }
    }

    /// <summary>A yes or no that equals the setting stays fixed, and goes back to following it on request.</summary>
    [Fact]
    public async Task A_yes_or_no_on_a_schedule_can_be_fixed_and_can_follow_the_setting_again()
    {
        var integrationId = await NewIntegrationAsync();
        await SaveSettingAsync(integrationId, Emit, "false");
        using var client = await SchedulerAsync();
        var id = await CreateAsync(client, integrationId, new { name = "Ada", emitDemoPlatformEvent = false });
        (await SavedAsync()).Should().BeEquivalentTo("name", "emitDemoPlatformEvent");

        var change = await client.PatchAsJsonAsync($"/api/schedules/{id}", new { inputs = new Dictionary<string, object?> { ["emitDemoPlatformEvent"] = null } });

        change.StatusCode.Should().Be(HttpStatusCode.OK, await change.Content.ReadAsStringAsync());
        (await SavedAsync()).Should().BeEquivalentTo("name");

        async Task<string[]> SavedAsync()
        {
            using var detail = await JsonAsync(await client.GetAsync($"/api/schedules/{id}"));
            return detail.RootElement.GetProperty("inputs").EnumerateObject().Select(p => p.Name).ToArray();
        }
    }

    [Fact]
    public async Task A_saved_setting_that_cannot_be_used_is_named_in_the_form_and_refuses_the_start()
    {
        var integrationId = await NewIntegrationAsync();
        await SaveSettingAsync(integrationId, Emit, "\"perhaps\"");
        using var client = await SchedulerAsync();

        using var form = await JsonAsync(await client.GetAsync($"/api/integrations/{integrationId}/procedures/{Greet}"));
        form.RootElement.GetProperty("startingValues").GetProperty("emitDemoPlatformEvent")
            .GetProperty("problem").GetString().Should().Contain(Emit);
        var launch = await client.PostAsJsonAsync($"/api/integrations/{integrationId}/procedures/{Greet}/launch", new { parameters = new { name = "Ada" } });

        launch.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await launch.Content.ReadAsStringAsync()).Should().Contain(Emit);
    }

    private static object Body(object inputs, bool enabled = true) => new
    {
        name = "Nightly", recurrenceExpression = "0 0 * * *", timeZone = "UTC", enabled, procedureId = Greet, inputs,
    };

    private static async Task<string> CreateAsync(HttpClient client, string integrationId, object inputs, bool enabled = true)
    {
        var response = await client.PostAsJsonAsync($"/api/integrations/{integrationId}/schedules", Body(inputs, enabled));
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        using var created = await JsonAsync(response);
        return created.RootElement.GetProperty("id").GetString()!;
    }

    private static async Task<JsonDocument> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return JsonDocument.Parse(text);
    }

    /// <summary>Everything a refused change could have touched.</summary>
    private async Task<object> SnapshotAsync(string integrationId)
    {
        await using var scope = fixture.Factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        var schedules = await db.ScheduleDefinitions.AsNoTracking().Where(s => s.IntegrationId == integrationId).OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.Enabled, s.Name, s.Version, s.ProcedureId, s.InputsJson }).ToListAsync();
        return new
        {
            Schedules = schedules,
            Assignments = await db.ScheduleAssignments.CountAsync(),
            Audits = await db.AuditLogs.CountAsync(a => a.Action.StartsWith("schedule.")),
        };
    }

    private async Task<string> NewIntegrationAsync()
    {
        var id = "int" + Guid.NewGuid().ToString("N")[..21];
        await using var scope = fixture.Factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        db.Integrations.Add(new IntegrationEntity
        {
            Id = id, DisplayName = "Scheduled " + id, ModuleId = ManagementGovernanceTestConstants.HelloWorldModuleId,
            ResourceContextId = ResourceContextIds.SharedValue, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        db.Bindings.Add(ManagementHostGovernanceFixture.DatabaseBinding("bnd" + id[3..], id));
        await db.SaveChangesAsync();
        return id;
    }

    /// <summary>A schedule from before schedules kept their procedure, turned off.</summary>
    private async Task<string> OldScheduleAsync(string integrationId)
    {
        var id = Guid.NewGuid().ToString("N")[..24];
        await using var scope = fixture.Factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        db.ScheduleDefinitions.Add(new ScheduleDefinitionEntity
        {
            Id = id, IntegrationId = integrationId, ResourceContextId = ResourceContextIds.SharedValue, Name = "Old", RecurrenceExpression = "0 0 * * *",
            TimeZone = "UTC", Enabled = false, TargetJobType = 0, TargetJobConfigurationJson = """{"workflowDefinitionId":"Sample.HelloWorld.HelloWorld"}""", Version = 1,
        });
        await db.SaveChangesAsync();
        return id;
    }

    private async Task SaveSettingAsync(string integrationId, string key, string valueJson)
    {
        await using var scope = fixture.Factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        db.PlatformSettingValues.Add(new PlatformSettingValueEntity
        {
            Id = $"{PlatformSettingScopeConstants.IntegrationKind}:{integrationId}:{key}", Key = key,
            ScopeKind = PlatformSettingScopeConstants.IntegrationKind, ScopeId = integrationId, ValueJson = valueJson,
            CreatedUtc = DateTimeOffset.UtcNow, UpdatedUtc = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<HttpClient> SchedulerAsync()
    {
        await using var scope = fixture.Factory!.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
        const string id = "usrgovernschedlaunch0001";
        if (!await db.Users.AnyAsync(u => u.Id == id))
        {
            // The two test roles that already exist, held together.
            db.AddUsersWithCurrentUsernames(new UserEntity { Id = id, Username = Scheduler, DisplayName = "Governance test — schedule launcher" });
            db.IdentityLinks.Add(new IdentityLinkEntity { Id = "idlkgrvnschedlaunch00001", UserId = id, Source = (int)IdentitySource.Local, ExternalId = Scheduler });
            db.UserRoles.AddRange(
                new UserRoleEntity { UserId = id, RoleId = ManagementGovernanceTestConstants.RoleProcedureLauncher },
                new UserRoleEntity { UserId = id, RoleId = ManagementGovernanceTestConstants.RoleIntegrationSchedule });
            await db.SaveChangesAsync();
        }

        return fixture.CreateAuthenticatedClient(Scheduler);
    }
}
