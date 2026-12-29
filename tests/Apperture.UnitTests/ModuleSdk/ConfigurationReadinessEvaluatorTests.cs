using System.Data;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Integration.Readiness;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ModuleSdk;

public sealed class ConfigurationReadinessEvaluatorTests
{
    private static readonly DateTimeOffset EvaluatedAt = DateTimeOffset.Parse("2026-07-21T12:00:00Z");

    private sealed class SettingAndSecret
    {
        [Input(Name = "PageSize")]
        public string PageSize { get; init; } = null!;

        [Input(Name = "ApiKey")]
        public SecretInput ApiKey { get; init; } = null!;
    }

    private sealed class EndpointSetting
    {
        [Input(Name = "Endpoint")]
        public string Endpoint { get; init; } = null!;
    }

    private sealed class TwoSettings
    {
        [Input(Name = "LocalOnly")]
        public string LocalOnly { get; init; } = null!;

        [Input(Name = "ExportFlag")]
        public string ExportFlag { get; init; } = null!;
    }

    private sealed class OptionalSetting
    {
        [Input(Name = "Note")]
        public string? Note { get; init; }
    }

    private sealed class Database
    {
        public required IDbConnection IntegrationDb { get; init; }
    }

    private sealed class DatabaseAndFiles
    {
        public required IDbConnection IntegrationDb { get; init; }

        public required IDisposable Sftp { get; init; }
    }

    private sealed class OptionalFiles
    {
        [Connection(Label = "SFTP")]
        public IDisposable? Sftp { get; init; }
    }

    private sealed class WarehouseConnection
    {
        public required IDbConnection Warehouse { get; init; }
    }

    [Fact]
    public void EvaluateIntegration_ready_when_no_required_dependencies()
    {
        var configuration = IntegrationConfiguration.Empty;
        var result = ConfigurationReadinessEvaluator.EvaluateIntegration(
            configuration,
            ConfigurationEvidenceSnapshot.Empty(),
            EvaluatedAt);

        result.IsReady.Should().BeTrue();
        result.Reasons.Should().BeEmpty();
    }

    [Fact]
    public void EvaluateIntegration_reports_missing_setting_and_secret()
    {
        var configuration = IntegrationConfiguration.Empty.WithSettings<SettingAndSecret>();

        var result = ConfigurationReadinessEvaluator.EvaluateIntegration(
            configuration,
            ConfigurationEvidenceSnapshot.Empty(),
            EvaluatedAt);

        result.IsReady.Should().BeFalse();
        result.Reasons.Should().Contain(r => r.Code == ConfigurationReadinessReasonCodes.MissingSetting && r.SettingKey == "PageSize");
        result.Reasons.Should().Contain(r => r.Code == ConfigurationReadinessReasonCodes.MissingSecret && r.SettingKey == "ApiKey");
    }

    [Fact]
    public void EvaluateIntegration_reports_missing_binding_and_invalid_setting()
    {
        var configuration = IntegrationConfiguration.Empty.WithSettings<EndpointSetting>().WithConnections<Database>();

        var evidence = ConfigurationEvidenceSnapshot.Empty() with
        {
            SettingValues = new Dictionary<string, object?> { ["Endpoint"] = "" },
            InvalidSettingKeys = new HashSet<string>(StringComparer.Ordinal) { "Endpoint" },
        };

        var result = ConfigurationReadinessEvaluator.EvaluateIntegration(
            configuration,
            evidence,
            EvaluatedAt);

        result.Reasons.Should().Contain(r => r.Code == ConfigurationReadinessReasonCodes.MissingConnectionBinding);
        result.Reasons.Should().Contain(r => r.Code == ConfigurationReadinessReasonCodes.InvalidSetting);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_unusable_saved_value_blocks_only_what_needs_the_setting(bool needed)
    {
        var configuration = IntegrationConfiguration.Empty.WithSettings<OptionalSetting>()
            .ForProcedure("run", needs => _ = needed ? needs.Setting<OptionalSetting>(s => s.Note) : needs);
        var evidence = ConfigurationEvidenceSnapshot.Empty() with
        {
            InvalidSettingKeys = new HashSet<string>(StringComparer.Ordinal) { "Note" },
        };

        var integration = ConfigurationReadinessEvaluator.EvaluateIntegration(configuration, evidence, EvaluatedAt);
        var procedure = ConfigurationReadinessEvaluator.EvaluateProcedure("run", configuration, evidence, EvaluatedAt);

        integration.Reasons.Should().ContainSingle(r =>
            r.Code == ConfigurationReadinessReasonCodes.InvalidSetting && r.Severity == ConfigurationReadinessSeverity.Advisory);
        procedure.IsExecutable.Should().Be(!needed);
        procedure.Reasons.Should().ContainSingle(r => r.Code == ConfigurationReadinessReasonCodes.InvalidSetting);
    }

    [Fact]
    public void EvaluateProcedure_uses_procedure_subset()
    {
        var configuration = IntegrationConfiguration.Empty.WithSettings<TwoSettings>().WithConnections<DatabaseAndFiles>()
            .ForProcedure("local-fixture", needs => needs.Setting<TwoSettings>(s => s.LocalOnly).Connection<DatabaseAndFiles>(c => c.IntegrationDb));

        var evidence = new ConfigurationEvidenceSnapshot(
            ModuleInstalled: true,
            IntegrationEnabled: true,
            SettingValues: new Dictionary<string, object?> { ["LocalOnly"] = "ok" },
            SecretPresence: new Dictionary<string, SecretPresenceState>(),
            InvalidSettingKeys: new HashSet<string>(StringComparer.Ordinal),
            Connections: new Dictionary<string, ConnectionEvidenceSnapshot>(StringComparer.Ordinal)
            {
                ["IntegrationDb"] = new ConnectionEvidenceSnapshot(
                    IsBound: true,
                    IsAvailable: true,
                    VerificationStatus: ConnectionVerificationStatusKind.Verified),
            },
            ModuleCheckFailures: Array.Empty<ModuleCheckFailure>());

        var local = ConfigurationReadinessEvaluator.EvaluateProcedure(
            "local-fixture",
            configuration,
            evidence,
            EvaluatedAt);
        local.IsExecutable.Should().BeTrue();

        var export = ConfigurationReadinessEvaluator.EvaluateProcedure(
            "export",
            configuration,
            evidence,
            EvaluatedAt);
        export.IsExecutable.Should().BeFalse();
        export.Reasons.Should().Contain(r => r.Code == ConfigurationReadinessReasonCodes.MissingSetting && r.SettingKey == "ExportFlag");
        export.Reasons.Should().Contain(r => r.Code == ConfigurationReadinessReasonCodes.MissingConnectionBinding && r.ConnectionKey == "Sftp");
    }

    [Fact]
    public void EvaluateIntegration_optional_dependency_unavailable_is_degraded_not_blocking()
    {
        var configuration = IntegrationConfiguration.Empty.WithConnections<OptionalFiles>();

        var result = ConfigurationReadinessEvaluator.EvaluateIntegration(
            configuration,
            ConfigurationEvidenceSnapshot.Empty(),
            EvaluatedAt);

        result.State.Should().Be(ConfigurationReadinessState.Degraded);
        result.Reasons.Should().ContainSingle(r =>
            r.Code == ConfigurationReadinessReasonCodes.OptionalDependencyUnavailable
            && r.Severity == ConfigurationReadinessSeverity.Advisory);
    }

    [Fact]
    public void EvaluateIntegration_a_retired_connection_cannot_be_enabled()
    {
        var configuration = IntegrationConfiguration.Empty.WithConnections<WarehouseConnection>();
        var evidence = new ConfigurationEvidenceSnapshot(
            true,
            true,
            new Dictionary<string, object?>(),
            new Dictionary<string, SecretPresenceState>(),
            new HashSet<string>(StringComparer.Ordinal),
            new Dictionary<string, ConnectionEvidenceSnapshot>
            {
                ["Warehouse"] = new(IsBound: true, IsDisabled: true),
            },
            []);

        var result = ConfigurationReadinessEvaluator.EvaluateIntegration(
            configuration,
            evidence,
            EvaluatedAt);

        var reason = result.Reasons.Should().ContainSingle(r => r.Code == ConfigurationReadinessReasonCodes.ConnectionDisabled).Which;
        reason.Message.Should().Contain("retired").And.Contain("cannot be used");
        reason.Message.Should().NotContainEquivalentOf("disabled");
        reason.RemediationHint.Should().Contain("another connection");
        reason.RemediationHint.Should().Contain("cannot be brought back");
        reason.RemediationHint.Should().NotContainEquivalentOf("Enable");
    }
}
