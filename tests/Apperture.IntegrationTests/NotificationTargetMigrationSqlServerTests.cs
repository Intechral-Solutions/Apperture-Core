using System.Text.Json;
using Apperture.Core.Application.Notifications;
using Apperture.Core.Domain.Notifications;
using Apperture.IntegrationTests.Audit;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Migrations;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Apperture.IntegrationTests;

/// <summary>Addresses stored by the previous release, one of each kind, through the real migration.</summary>
[Collection(SqlServerIntegrationCollection.Name)]
public sealed class NotificationTargetMigrationSqlServerTests
{
    private const string Previous = "20261230120000_Inp12_OneLaunchPath";

    [Fact]
    public async Task Stored_addresses_become_targets_or_are_cleared_and_counted()
    {
        await using var scratch = await AuditSqlScratch.CreateAtMigrationAsync("Apperture_Nav28_", Previous);

        // The address of a notification, and the target it must become. Null is cleared.
        (string? Address, string? Target)[] instances =
        [
            ("/integrations/int-1/schedule-diagnostics", "integration~int-1~schedule-diagnostics"),
            ("/integrations/int-1", "integration~int-1"),
            ("/integrations/int-1/settings", "integration~int-1~configuration"),
            (" /runs/run-1 ", "run~run-1"),
            ("https://ui.example/schedules/sch-1", "schedule~sch-1"),
            ("/config/notifications/definitions/platform.schedule.expected_run_missing", "notification_definition~platform.schedule.expected_run_missing"),
            ("/config/governance/users/u1/role-derived-access", "user~u1~role-derived-access"),
            ("/runtimes/rt1/controls/shutdown/requests", "runtime_instance~rt1"),
            ("https://evil.example/runs/run-1", null),
            ("https://ui.example.evil.example/runs/run-1", null),
            ("//evil.example/runs/run-1", null),
            ("/integrations/new", null),
            ("/integrations/", null),
            ("/integrations/int-1/unknown", null),
            ("/runs/run-1?tab=steps", null),
            ("/runs/run%2F1", null),
            ("/runs/..", null),
            ("/runs", null),
            ("", null),
            (null, null),
        ];
        for (var i = 0; i < instances.Length; i++)
        {
            await scratch.ExecuteAsync($$"""
                INSERT INTO NotificationInstances (Id, NotificationDefinitionId, NotificationKind, Status, InstanceDedupeKey, RenderedSubject,
                    RenderedSummary, RenderedBodyText, TemplateVersionHash, RenderContextJson, CreatedAtUtc, UpdatedAtUtc, RenderedActionUrl)
                VALUES (N'n{{i}}', N'def', N'activation', N'pending', N'k{{i}}', N's', N's', N'b', N'h',
                    N'{"instance.baseUrl":"https://ui.example"}', SYSUTCDATETIME(), SYSUTCDATETIME(), {{Sql(instances[i].Address)}});
                """);
        }

        const string builtIn = """{"subject":"old","actionUrl":"/integrations/{{integration.id}}/schedule-diagnostics"}""";
        await scratch.ExecuteAsync($"""
            UPDATE NotificationDefinitions SET TemplateJson = {Sql(builtIn)}
            WHERE Id = N'{NotificationDefinitionIds.PlatformScheduleExpectedRunMissing}';
            """);
        await TemplateAsync("own", """
            {"subject":"keep","actionUrl":"/integrations/{{integration.id}}/schedule-diagnostics","variants":{
              "activation":{"actionUrl":"{{instance.baseUrl}}/runs/{{ run.id }}"},
              "reminder":{"subject":"r","actionUrl":"https://evil.example/{{run.id}}"},
              "resolved":{"actionUrl":""},
              "escalation":{"subject":"e"}}}
            """);
        await TemplateAsync("outside", """{"subject":"keep","actionUrl":"//evil.example/{{integration.id}}"}""");
        await TemplateAsync("fixed", """{"subject":"keep","actionUrl":"/integrations/int-1"}""");
        await TemplateAsync("cased", """{"Subject":"keep","ActionURL":"/schedules/{{schedule.id}}","Variants":{"activation":{"ACTIONURL":null}}}""");
        await TemplateAsync("neighbours", """{"variants":{"activation":{"actionUrl":null},"reminder":{"subject":"\"r\" / é","n":[1,{"a":true}],"actionUrl":null}}}""");
        await TemplateAsync("without", """{"subject":"keep"}""");
        const string loose = """{"subject":"keep","actionUrl":"https://evil.example",}""";
        await TemplateAsync("loose", loose);

        var log = new PrintedLines();
        await using (var db = scratch.NewDb())
            await AppertureDatabaseMigrator.MigrateAsync(db, log);

        await using (var db = scratch.NewDb())
        {
            (await db.Database.GetAppliedMigrationsAsync()).Should().Contain(Nav28_NotificationTargets.MigrationId);
            var store = new SqlNotificationInstanceStore(db);
            for (var i = 0; i < instances.Length; i++)
            {
                var stored = await store.GetByIdAsync(NotificationInstanceId.From($"n{i}"));
                (stored!.Target?.ToCompact()).Should().Be(instances[i].Target, instances[i].Address ?? "no address");
            }

            (await db.NotificationInstances.CountAsync(n => n.TargetType != null)).Should().Be(8, "nothing is stored that cannot be opened");
        }

        (await TemplateOfAsync(NotificationDefinitionIds.PlatformScheduleExpectedRunMissing))
            .Should().Be(ExpectedRunMissingNotificationDefinitionSeed.TemplateJson);
        Same(await TemplateOfAsync("own"), """
            {"subject":"keep","target":{"source":"integration","view":"schedule-diagnostics"},"variants":{
              "activation":{"target":{"source":"run"}},
              "reminder":{"subject":"r","target":{"source":"none"}},
              "resolved":{"target":{"source":"none"}},
              "escalation":{"subject":"e"}}}
            """);
        Same(await TemplateOfAsync("outside"), """{"subject":"keep"}""");
        Same(await TemplateOfAsync("fixed"), """{"subject":"keep"}""");
        Same(await TemplateOfAsync("cased"), """{"Subject":"keep","Variants":{"activation":{}},"target":{"source":"schedule"}}""");
        Same(await TemplateOfAsync("neighbours"), """{"variants":{"activation":{},"reminder":{"subject":"\"r\" / é","n":[1,{"a":true}]}}}""");
        Same(await TemplateOfAsync("without"), """{"subject":"keep"}""");
        (await TemplateOfAsync("loose")).Should().Be(loose, "SQL Server cannot read it, and the address in it is no longer read");

        log.Lines.Should().Contain("Database migration: Notification templates: 3 action addresses converted to targets, 3 cleared.");
        log.Lines.Should().Contain("Database migration: Notifications: 8 action addresses converted to targets, 10 cleared.");

        await scratch.MigrateToAsync(Previous);
        (await scratch.ScalarAsync<int>("SELECT COUNT(*) FROM NotificationInstances WHERE RenderedActionUrl IS NULL;"))
            .Should().Be(instances.Length, "going back restores the column without the addresses");

        async Task TemplateAsync(string id, string template) =>
            await scratch.ExecuteAsync($"""
                INSERT INTO NotificationDefinitions (Id, DisplayName, SourceKind, Origin, Scope, Mutability, IsEnabled, RuleJson, TemplateJson,
                    CreatedAtUtc, UpdatedAtUtc, ToastEnabledByDefault)
                VALUES (N'{id}', N'{id}', N'platformEvent', N'userCreated', N'platform', N'fullyMutable', 1, N'[]', {Sql(template)},
                    SYSUTCDATETIME(), SYSUTCDATETIME(), 0);
                """);

        async Task<string> TemplateOfAsync(string id) =>
            await scratch.ScalarAsync<string>($"SELECT TemplateJson FROM NotificationDefinitions WHERE Id = N'{id}';");
    }

    private static string Sql(string? value) => value is null ? "NULL" : $"N'{value.Replace("'", "''")}'";

    private static void Same(string actual, string expected) =>
        JsonElement.DeepEquals(JsonDocument.Parse(actual).RootElement, JsonDocument.Parse(expected).RootElement)
            .Should().BeTrue("{0} should be {1}", actual, expected);

    private sealed class PrintedLines : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
