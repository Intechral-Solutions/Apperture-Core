using System.Text;
using System.Text.Json;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Integration.Readiness;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Integration.Testing;

/// <summary>In-memory configuration harness for integration procedure tests (persistence-free).</summary>
public sealed class IntegrationConfigurationTestContext
{
    private readonly Dictionary<string, object?> _settings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SecretPresenceState> _secrets = new(StringComparer.Ordinal);
    private readonly HashSet<string> _invalidSettings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConnectionEvidenceSnapshot> _connections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _connectionCapabilities = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _secretValues = new(StringComparer.Ordinal);
    private readonly List<ModuleCheckFailure> _moduleChecks = [];

    public bool ModuleInstalled { get; set; } = true;

    public bool IntegrationEnabled { get; set; } = true;

    public IntegrationConfigurationTestContext WithSetting(string key, object? value)
    {
        _settings[key] = value;
        return this;
    }

    public IntegrationConfigurationTestContext WithInvalidSetting(string key, object? value = null)
    {
        _settings[key] = value;
        _invalidSettings.Add(key);
        return this;
    }

    public IntegrationConfigurationTestContext WithSecret(string key, string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintext);
        _secrets[key] = SecretPresenceState.Present;
        _secretValues[key] = plaintext;
        return this;
    }

    public IntegrationConfigurationTestContext WithMissingSecret(string key)
    {
        _secrets[key] = SecretPresenceState.Missing;
        _secretValues.Remove(key);
        return this;
    }

    public IntegrationConfigurationTestContext WithInvalidSecretReference(string key)
    {
        _secrets[key] = SecretPresenceState.InvalidReference;
        _secretValues.Remove(key);
        return this;
    }

    public IntegrationConfigurationTestContext WithConnectionBinding(
        string key,
        object capability,
        ConnectionEvidenceSnapshot? evidence = null)
    {
        ArgumentNullException.ThrowIfNull(capability);
        _connectionCapabilities[key] = capability;
        _connections[key] = evidence ?? new ConnectionEvidenceSnapshot(
            IsBound: true,
            IsAvailable: true,
            VerificationStatus: ConnectionVerificationStatusKind.Verified);
        return this;
    }

    public IntegrationConfigurationTestContext WithConnectionEvidence(string key, ConnectionEvidenceSnapshot evidence)
    {
        _connections[key] = evidence;
        return this;
    }

    public IntegrationConfigurationTestContext WithVerificationState(
        string key,
        ConnectionVerificationStatusKind status)
    {
        if (_connections.TryGetValue(key, out var existing))
        {
            _connections[key] = existing with { VerificationStatus = status };
        }
        else
        {
            _connections[key] = new ConnectionEvidenceSnapshot(
                IsBound: true,
                VerificationStatus: status);
        }

        return this;
    }

    public IntegrationConfigurationTestContext WithModuleCheckFailure(ModuleCheckFailure failure)
    {
        _moduleChecks.Add(failure);
        return this;
    }

    public ConfigurationEvidenceSnapshot ToEvidenceSnapshot() =>
        new(
            ModuleInstalled,
            IntegrationEnabled,
            new Dictionary<string, object?>(_settings, StringComparer.Ordinal),
            new Dictionary<string, SecretPresenceState>(_secrets, StringComparer.Ordinal),
            new HashSet<string>(_invalidSettings, StringComparer.Ordinal),
            new Dictionary<string, ConnectionEvidenceSnapshot>(_connections, StringComparer.Ordinal),
            _moduleChecks.ToList());

    public ConfigurationReadinessResult EvaluateIntegration(IIntegrationConfigurationContributor contributor) =>
        ConfigurationReadinessEvaluator.EvaluateIntegration(
            contributor.GetIntegrationConfiguration(),
            ToEvidenceSnapshot(),
            DateTimeOffset.UtcNow);

    public ProcedureReadinessResult EvaluateProcedure(
        IIntegrationConfigurationContributor contributor,
        string procedureId) =>
        ConfigurationReadinessEvaluator.EvaluateProcedure(
            procedureId,
            contributor.GetIntegrationConfiguration(),
            ToEvidenceSnapshot(),
            DateTimeOffset.UtcNow);

    /// <summary>The saved settings as a step would read them, for the module whose settings <paramref name="contributor"/> declares.</summary>
    public IIntegrationSettingsAccessor CreateSettingsAccessor(IIntegrationConfigurationContributor contributor)
    {
        ArgumentNullException.ThrowIfNull(contributor);
        var saved = new Dictionary<string, object?>(_settings, StringComparer.Ordinal);
        foreach (var key in _invalidSettings)
            saved[key] = new UnusableSetting($"{key} has a saved value that is not allowed.");
        foreach (var (key, state) in _secrets.Where(s => s.Value != SecretPresenceState.Missing))
        {
            saved[key] = new SecretInput(_ => state == SecretPresenceState.Present
                ? ValueTask.FromResult(_secretValues[key])
                : throw IntegrationConfigurationException.InvalidSecretReference(key));
        }

        return new TestIntegrationSettingsAccessor(contributor.GetIntegrationConfiguration().Settings, saved);
    }

    public IIntegrationConnectionAccessor CreateConnectionAccessor() =>
        new TestIntegrationConnectionAccessor(_connectionCapabilities, _connections);
}

internal sealed class TestIntegrationSettingsAccessor(InputSpecification declared, IReadOnlyDictionary<string, object?> saved)
    : IIntegrationSettingsAccessor
{
    public ValueTask<T> ReadAsync<T>(CancellationToken cancellationToken = default)
        where T : class =>
        ValueTask.FromResult(IntegrationSettingsReader.Read<T>(declared, saved));
}

internal sealed class TestIntegrationConnectionAccessor : IIntegrationConnectionAccessor
{
    private readonly IReadOnlyDictionary<string, object> _capabilities;
    private readonly IReadOnlyDictionary<string, ConnectionEvidenceSnapshot> _evidence;

    public TestIntegrationConnectionAccessor(
        IReadOnlyDictionary<string, object> capabilities,
        IReadOnlyDictionary<string, ConnectionEvidenceSnapshot> evidence)
    {
        _capabilities = capabilities;
        _evidence = evidence;
    }

    public ValueTask<T> GetRequiredAsync<T>(string connectionKey, CancellationToken cancellationToken = default)
        where T : class
    {
        var value = TryGetAsync<T>(connectionKey, cancellationToken).AsTask().GetAwaiter().GetResult();
        if (value is null)
            throw IntegrationConfigurationException.MissingConnection(connectionKey);
        return ValueTask.FromResult(value);
    }

    public ValueTask<T?> TryGetAsync<T>(string connectionKey, CancellationToken cancellationToken = default)
        where T : class
    {
        if (!_capabilities.TryGetValue(connectionKey, out var capability))
            return ValueTask.FromResult<T?>(null);

        if (capability is not T typed)
        {
            throw IntegrationConfigurationException.ConnectionUnavailable(
                connectionKey,
                $"Bound capability is {capability.GetType().FullName}, not {typeof(T).FullName}.");
        }

        return ValueTask.FromResult<T?>(typed);
    }

    public ValueTask<bool> IsBoundAsync(string connectionKey, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult(
            _evidence.TryGetValue(connectionKey, out var snap) && snap.IsBound
            || _capabilities.ContainsKey(connectionKey));
}

/// <summary>Asserts secret plaintext never appears in captured test surfaces.</summary>
public static class SecretLeakageAssertions
{
    public static void AssertSecretAbsent(
        string secretPlaintext,
        IntegrationProcedureExecution execution,
        params string?[] additionalSurfaces)
    {
        ArgumentException.ThrowIfNullOrEmpty(secretPlaintext);
        ArgumentNullException.ThrowIfNull(execution);

        var surfaces = new List<string>();
        foreach (var evt in execution.PublishedEvents)
        {
            surfaces.Add(evt.Type);
            surfaces.Add(evt.SignalName);
            surfaces.Add(Serialize(evt.Payload));
        }

        foreach (var log in execution.Logs)
        {
            surfaces.Add(log.Code);
            surfaces.Add(log.Message);
            surfaces.Add(Serialize(log.Data));
        }

        foreach (var group in execution.OperationGroups)
            surfaces.Add(Serialize(group));

        foreach (var item in execution.OperationItems)
            surfaces.Add(Serialize(item));

        surfaces.Add(Serialize(execution.Result));
        surfaces.AddRange(additionalSurfaces.Where(s => !string.IsNullOrEmpty(s))!);

        foreach (var surface in surfaces)
        {
            if (surface.Contains(secretPlaintext, StringComparison.Ordinal))
                throw new InvalidOperationException("Secret plaintext leaked into a captured test surface.");
        }
    }

    public static void AssertSecretAbsentFromReadiness(string secretPlaintext, ConfigurationReadinessResult readiness)
    {
        ArgumentException.ThrowIfNullOrEmpty(secretPlaintext);
        foreach (var reason in readiness.Reasons)
        {
            if (reason.Message.Contains(secretPlaintext, StringComparison.Ordinal)
                || (reason.RemediationHint?.Contains(secretPlaintext, StringComparison.Ordinal) ?? false))
            {
                throw new InvalidOperationException("Secret plaintext leaked into readiness text.");
            }
        }
    }

    private static string Serialize(object? value)
    {
        if (value is null)
            return string.Empty;
        if (value is string s)
            return s;
        try
        {
            return JsonSerializer.Serialize(value);
        }
        catch
        {
            return value.ToString() ?? string.Empty;
        }
    }
}
