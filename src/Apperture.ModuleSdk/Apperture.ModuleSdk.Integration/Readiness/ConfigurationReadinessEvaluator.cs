using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Integration.Readiness;

/// <summary>
/// Pure readiness evaluation over declared requirements and supplied evidence snapshots.
/// Platform adapters gather evidence; this type remains persistence-free for the testing toolkit.
/// </summary>
public static class ConfigurationReadinessEvaluator
{
    public static ConfigurationReadinessResult EvaluateIntegration(
        IntegrationConfiguration configuration,
        ConfigurationEvidenceSnapshot evidence,
        DateTimeOffset evaluatedAtUtc)
    {
        var reasons = new List<ConfigurationReadinessReason>();

        if (!evidence.ModuleInstalled)
        {
            reasons.Add(new ConfigurationReadinessReason(
                ConfigurationReadinessReasonCodes.ModuleNotInstalled,
                "The integration module is not installed on this instance.",
                RemediationHint: "Install and enable the module for this deployment."));
        }

        if (!evidence.IntegrationEnabled)
        {
            reasons.Add(new ConfigurationReadinessReason(
                ConfigurationReadinessReasonCodes.IntegrationDisabled,
                "The integration is disabled or not active.",
                RemediationHint: "Enable the integration before launching procedures."));
        }

        EvaluateSettings(configuration.Settings.Fields, requiredKeys: null, evidence, reasons);
        EvaluateConnections(configuration.Connections, requiredKeys: null, evidence, reasons);

        foreach (var check in evidence.ModuleCheckFailures)
        {
            reasons.Add(new ConfigurationReadinessReason(
                ConfigurationReadinessReasonCodes.ModuleCheckFailed,
                check.Message,
                SettingKey: check.SettingKey,
                ConnectionKey: check.ConnectionKey,
                RemediationHint: check.RemediationHint));
        }

        return ConfigurationReadinessResult.FromReasons(reasons, evaluatedAtUtc);
    }

    public static ProcedureReadinessResult EvaluateProcedure(
        string procedureId,
        IntegrationConfiguration configuration,
        ConfigurationEvidenceSnapshot evidence,
        DateTimeOffset evaluatedAtUtc)
    {
        var set = configuration.Procedures.FirstOrDefault(p =>
            string.Equals(p.ProcedureId, procedureId, StringComparison.Ordinal));

        IReadOnlyCollection<string>? requiredSettings = set?.Settings;
        IReadOnlyCollection<string>? requiredConnections = set?.Connections;

        // When no procedure set exists, fall back to all module-required declarations.
        if (set is null)
        {
            requiredSettings = null;
            requiredConnections = null;
        }

        var reasons = new List<ConfigurationReadinessReason>();

        if (!evidence.ModuleInstalled)
        {
            reasons.Add(new ConfigurationReadinessReason(
                ConfigurationReadinessReasonCodes.ModuleNotInstalled,
                "The integration module is not installed on this instance.",
                RemediationHint: "Install and enable the module for this deployment."));
        }

        if (!evidence.IntegrationEnabled)
        {
            reasons.Add(new ConfigurationReadinessReason(
                ConfigurationReadinessReasonCodes.IntegrationDisabled,
                "The integration is disabled or not active.",
                RemediationHint: "Enable the integration before launching procedures."));
        }

        EvaluateSettings(configuration.Settings.Fields, requiredSettings, evidence, reasons);
        EvaluateConnections(configuration.Connections, requiredConnections, evidence, reasons);

        foreach (var check in evidence.ModuleCheckFailures)
        {
            reasons.Add(new ConfigurationReadinessReason(
                ConfigurationReadinessReasonCodes.ModuleCheckFailed,
                check.Message,
                SettingKey: check.SettingKey,
                ConnectionKey: check.ConnectionKey,
                RemediationHint: check.RemediationHint));
        }

        return ProcedureReadinessResult.FromReasons(procedureId, reasons, evaluatedAtUtc);
    }

    private static void EvaluateSettings(
        IReadOnlyList<InputField> settings,
        IReadOnlyCollection<string>? requiredKeys,
        ConfigurationEvidenceSnapshot evidence,
        List<ConfigurationReadinessReason> reasons)
    {
        foreach (var setting in settings)
        {
            var mustHave = requiredKeys is null
                ? setting.Required
                : requiredKeys.Contains(setting.Name);

            if (!mustHave)
            {
                // Nothing has to be set here, but a step that reads the saved value would fail.
                if (evidence.InvalidSettingKeys.Contains(setting.Name))
                    reasons.Add(InvalidSetting(setting, ConfigurationReadinessSeverity.Advisory));
                continue;
            }

            if (setting.Type == InputType.Secret)
            {
                if (!evidence.SecretPresence.TryGetValue(setting.Name, out var presence) || presence == SecretPresenceState.Missing)
                {
                    reasons.Add(new ConfigurationReadinessReason(
                        ConfigurationReadinessReasonCodes.MissingSecret,
                        $"Required secret '{setting.Label ?? setting.Name}' is not configured.",
                        SettingKey: setting.Name,
                        RemediationHint: $"Set the secret for '{setting.Name}'."));
                    continue;
                }

                if (presence == SecretPresenceState.InvalidReference)
                {
                    reasons.Add(new ConfigurationReadinessReason(
                        ConfigurationReadinessReasonCodes.InvalidSecretReference,
                        $"Secret for '{setting.Label ?? setting.Name}' has an invalid reference.",
                        SettingKey: setting.Name,
                        RemediationHint: $"Replace the secret for '{setting.Name}'."));
                }

                continue;
            }

            // Prefer explicit invalid evidence over missing when the key is flagged.
            if (evidence.InvalidSettingKeys.Contains(setting.Name))
            {
                reasons.Add(InvalidSetting(setting, ConfigurationReadinessSeverity.Blocking));
                continue;
            }

            if (!evidence.SettingValues.TryGetValue(setting.Name, out var value) || value is null || IsBlank(value))
            {
                // Defaults satisfy optional presence when the declaration supplies a safe default.
                if (setting.Default is not null)
                    continue;

                reasons.Add(new ConfigurationReadinessReason(
                    ConfigurationReadinessReasonCodes.MissingSetting,
                    $"Required setting '{setting.Label ?? setting.Name}' is not configured.",
                    SettingKey: setting.Name,
                    RemediationHint: $"Configure '{setting.Name}'."));
            }
        }
    }

    private static ConfigurationReadinessReason InvalidSetting(InputField setting, ConfigurationReadinessSeverity severity) =>
        new(
            ConfigurationReadinessReasonCodes.InvalidSetting,
            $"Setting '{setting.Label ?? setting.Name}' has a saved value that is no longer allowed.",
            severity,
            SettingKey: setting.Name,
            RemediationHint: $"Correct the value for '{setting.Name}'.");

    private static void EvaluateConnections(
        IReadOnlyList<ConnectionRequirement> connections,
        IReadOnlyCollection<string>? requiredKeys,
        ConfigurationEvidenceSnapshot evidence,
        List<ConfigurationReadinessReason> reasons)
    {
        foreach (var connection in connections)
        {
            var mustHave = requiredKeys is null
                ? connection.Required
                : requiredKeys.Contains(connection.Name);

            if (!evidence.Connections.TryGetValue(connection.Name, out var snap))
            {
                if (!mustHave)
                {
                    reasons.Add(new ConfigurationReadinessReason(
                        ConfigurationReadinessReasonCodes.OptionalDependencyUnavailable,
                        $"Optional connection '{connection.Label}' is not bound.",
                        ConfigurationReadinessSeverity.Advisory,
                        ConnectionKey: connection.Name,
                        RemediationHint: $"Bind a compatible connection to '{connection.Name}' when needed."));
                    continue;
                }

                reasons.Add(new ConfigurationReadinessReason(
                    ConfigurationReadinessReasonCodes.MissingConnectionBinding,
                    $"Required connection '{connection.Label}' is not bound.",
                    ConnectionKey: connection.Name,
                    RemediationHint: $"Bind a compatible connection to '{connection.Name}'."));
                continue;
            }

            if (!snap.IsBound)
            {
                if (!mustHave)
                {
                    reasons.Add(new ConfigurationReadinessReason(
                        ConfigurationReadinessReasonCodes.OptionalDependencyUnavailable,
                        $"Optional connection '{connection.Label}' is not bound.",
                        ConfigurationReadinessSeverity.Advisory,
                        ConnectionKey: connection.Name));
                    continue;
                }

                reasons.Add(new ConfigurationReadinessReason(
                    ConfigurationReadinessReasonCodes.MissingConnectionBinding,
                    $"Required connection '{connection.Label}' is not bound.",
                    ConnectionKey: connection.Name,
                    RemediationHint: $"Bind a compatible connection to '{connection.Name}'."));
                continue;
            }

            if (snap.IsDisabled)
            {
                var severity = mustHave
                    ? ConfigurationReadinessSeverity.Blocking
                    : ConfigurationReadinessSeverity.Advisory;
                reasons.Add(new ConfigurationReadinessReason(
                    mustHave
                        ? ConfigurationReadinessReasonCodes.ConnectionDisabled
                        : ConfigurationReadinessReasonCodes.OptionalDependencyUnavailable,
                    $"Connection '{connection.Label}' is retired and cannot be used.",
                    severity,
                    ConnectionKey: connection.Name,
                    RemediationHint: "Select another connection. A retired connection cannot be brought back."));
                continue;
            }

            if (!snap.IsAvailable)
            {
                var severity = mustHave
                    ? ConfigurationReadinessSeverity.Blocking
                    : ConfigurationReadinessSeverity.Advisory;
                reasons.Add(new ConfigurationReadinessReason(
                    mustHave
                        ? ConfigurationReadinessReasonCodes.ConnectionUnavailable
                        : ConfigurationReadinessReasonCodes.OptionalDependencyUnavailable,
                    $"Connection '{connection.Label}' is unavailable.",
                    severity,
                    ConnectionKey: connection.Name));
                continue;
            }

            if (snap.IncompatibleType)
            {
                reasons.Add(new ConfigurationReadinessReason(
                    ConfigurationReadinessReasonCodes.IncompatibleConnectionType,
                    $"Bound connection for '{connection.Label}' is not compatible.",
                    mustHave ? ConfigurationReadinessSeverity.Blocking : ConfigurationReadinessSeverity.Advisory,
                    ConnectionKey: connection.Name,
                    RemediationHint: "Select a connection that matches the required capability."));
                continue;
            }

            EvaluateVerification(connection, snap, mustHave, reasons);
        }
    }

    private static void EvaluateVerification(
        ConnectionRequirement connection,
        ConnectionEvidenceSnapshot snap,
        bool mustHave,
        List<ConfigurationReadinessReason> reasons)
    {
        if (connection.Verification == ConnectionVerificationExpectation.UnsupportedOk)
            return;

        var advisoryOnly =
            connection.Verification == ConnectionVerificationExpectation.Advisory || !mustHave;

        var severity = advisoryOnly
            ? ConfigurationReadinessSeverity.Advisory
            : ConfigurationReadinessSeverity.Blocking;

        switch (snap.VerificationStatus)
        {
            case ConnectionVerificationStatusKind.Verified:
                return;
            case ConnectionVerificationStatusKind.ConfiguredUnverified:
                reasons.Add(new ConfigurationReadinessReason(
                    ConfigurationReadinessReasonCodes.VerificationUnverified,
                    $"Connection '{connection.Label}' has not been verified.",
                    severity,
                    ConnectionKey: connection.Name,
                    RemediationHint: "Run connection verification."));
                break;
            case ConnectionVerificationStatusKind.StaleAfterConfigurationChange:
                reasons.Add(new ConfigurationReadinessReason(
                    ConfigurationReadinessReasonCodes.VerificationStale,
                    $"Verification for '{connection.Label}' is stale after a configuration change.",
                    severity,
                    ConnectionKey: connection.Name,
                    RemediationHint: "Re-run connection verification."));
                break;
            case ConnectionVerificationStatusKind.UnsupportedVerification:
                if (connection.Verification == ConnectionVerificationExpectation.Required)
                {
                    reasons.Add(new ConfigurationReadinessReason(
                        ConfigurationReadinessReasonCodes.VerificationUnsupported,
                        $"Connection '{connection.Label}' does not support verification but verification is required.",
                        severity,
                        ConnectionKey: connection.Name));
                }
                break;
            case ConnectionVerificationStatusKind.InvalidCredentials:
            case ConnectionVerificationStatusKind.EndpointUnreachable:
            case ConnectionVerificationStatusKind.InvalidConfiguration:
                reasons.Add(new ConfigurationReadinessReason(
                    ConfigurationReadinessReasonCodes.VerificationFailed,
                    $"Verification for '{connection.Label}' failed ({snap.VerificationStatus}).",
                    severity,
                    ConnectionKey: connection.Name,
                    RemediationHint: "Fix connection configuration and re-verify."));
                break;
        }
    }

    private static bool IsBlank(object value) =>
        value is string s && string.IsNullOrWhiteSpace(s);
}

public enum SecretPresenceState
{
    Missing = 0,
    Present = 1,
    InvalidReference = 2,
}

public sealed record ModuleCheckFailure(
    string Message,
    string? SettingKey = null,
    string? ConnectionKey = null,
    string? RemediationHint = null);

public sealed record ConnectionEvidenceSnapshot(
    bool IsBound,
    bool IsAvailable = true,
    bool IsDisabled = false,
    bool IncompatibleType = false,
    ConnectionVerificationStatusKind VerificationStatus = ConnectionVerificationStatusKind.ConfiguredUnverified);

/// <summary>Persistence-free evidence bag for readiness evaluation.</summary>
public sealed record ConfigurationEvidenceSnapshot(
    bool ModuleInstalled,
    bool IntegrationEnabled,
    IReadOnlyDictionary<string, object?> SettingValues,
    IReadOnlyDictionary<string, SecretPresenceState> SecretPresence,
    IReadOnlySet<string> InvalidSettingKeys,
    IReadOnlyDictionary<string, ConnectionEvidenceSnapshot> Connections,
    IReadOnlyList<ModuleCheckFailure> ModuleCheckFailures)
{
    public static ConfigurationEvidenceSnapshot Empty(bool moduleInstalled = true, bool integrationEnabled = true) =>
        new(
            moduleInstalled,
            integrationEnabled,
            new Dictionary<string, object?>(),
            new Dictionary<string, SecretPresenceState>(),
            new HashSet<string>(StringComparer.Ordinal),
            new Dictionary<string, ConnectionEvidenceSnapshot>(StringComparer.Ordinal),
            Array.Empty<ModuleCheckFailure>());
}
