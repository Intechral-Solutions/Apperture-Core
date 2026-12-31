using System.Linq.Expressions;
using System.Reflection;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>
/// What an integration of a module is configured with: its settings, the connections it needs and which of them each procedure
/// cannot run without. Each part is described by a class.
/// </summary>
/// <example>
/// <code>
/// IntegrationConfiguration.Empty
///     .WithSettings&lt;ImportSettings&gt;()
///     .WithConnections&lt;ImportConnections&gt;()
///     .ForProcedure("Acme.Import.procedures.run", needs => needs
///         .Setting&lt;ImportSettings&gt;(s => s.Folder)
///         .Connection&lt;ImportConnections&gt;(c => c.Database));
/// </code>
/// </example>
/// <remarks>A faulty description does not throw. It lists its <see cref="Faults"/>, and hosts refuse to start on them.</remarks>
public sealed class IntegrationConfiguration
{
    private static readonly InputSpecification NoSettings = new("none", 1, []);

    private IntegrationConfiguration(
        InputSpecification settings,
        IReadOnlyList<ConnectionRequirement> connections,
        IReadOnlyList<ProcedureNeeds> procedures,
        IReadOnlyList<string> faults,
        Type? settingsType,
        Type? connectionsType)
    {
        Settings = settings;
        Connections = connections;
        Procedures = procedures;
        Faults = faults;
        SettingsType = settingsType;
        ConnectionsType = connectionsType;
    }

    public static IntegrationConfiguration Empty { get; } = new(NoSettings, [], [], [], null, null);

    /// <summary>The settings in the order they are declared. Without any, a specification with no fields.</summary>
    public InputSpecification Settings { get; }

    public IReadOnlyList<ConnectionRequirement> Connections { get; }

    /// <summary>Procedures that need only a part. A procedure that is not listed needs everything that is required.</summary>
    public IReadOnlyList<ProcedureNeeds> Procedures { get; }

    /// <summary>What is wrong with this description. Empty for a usable one.</summary>
    public IReadOnlyList<string> Faults { get; }

    internal Type? SettingsType { get; }

    internal Type? ConnectionsType { get; }

    /// <summary>The settings, described with the same attributes as launch inputs.</summary>
    public IntegrationConfiguration WithSettings<T>()
        where T : class
    {
        var settings = InputSpecification.For<T>();
        List<string> faults = [.. Faults, .. settings.Faults.Select(f => f.Message)];
        if (SettingsType is not null)
            faults.Add($"The settings are described twice, by '{SettingsType.Name}' and '{typeof(T).Name}'.");
        foreach (var field in settings.Fields.Where(f => f.PlatformSupplied))
            faults.Add($"Setting '{field.Name}' is marked as supplied by Apperture, which only a launch input can be.");
        foreach (var field in settings.Fields.Where(f => f.FromSetting is not null))
            faults.Add($"Setting '{field.Name}' takes its value from another setting, which only a launch input can do.");
        return new(settings, Connections, Procedures, faults, typeof(T), ConnectionsType);
    }

    /// <summary>The connections: one property for each, marked with <see cref="ConnectionAttribute"/>.</summary>
    public IntegrationConfiguration WithConnections<T>()
        where T : class
    {
        List<string> faults = [.. Faults];
        if (ConnectionsType is not null)
            faults.Add($"The connections are described twice, by '{ConnectionsType.Name}' and '{typeof(T).Name}'.");
        return new(Settings, ConnectionClassReader.Read(typeof(T), faults), Procedures, faults, SettingsType, typeof(T));
    }

    /// <summary>
    /// Names the settings and connections that one procedure cannot run without. It needs none that are not named. Call this after
    /// <see cref="WithSettings{T}"/> and <see cref="WithConnections{T}"/>.
    /// </summary>
    public IntegrationConfiguration ForProcedure(string procedureId, Action<ProcedureNeedsBuilder> needs)
    {
        ArgumentNullException.ThrowIfNull(needs);
        List<string> faults = [.. Faults];
        if (string.IsNullOrWhiteSpace(procedureId))
            faults.Add("A list of needs does not name its procedure.");
        else if (Procedures.Any(p => string.Equals(p.ProcedureId, procedureId, StringComparison.Ordinal)))
            faults.Add($"The needs of procedure '{procedureId}' are listed twice.");

        var builder = new ProcedureNeedsBuilder(this, procedureId, faults);
        needs(builder);
        return new(Settings, Connections, [.. Procedures, builder.Build()], faults, SettingsType, ConnectionsType);
    }
}

/// <summary>What one procedure cannot run without.</summary>
public sealed record ProcedureNeeds(string ProcedureId, IReadOnlyList<string> Settings, IReadOnlyList<string> Connections);

/// <summary>Picks settings and connections by property, so that a wrong name does not compile.</summary>
public sealed class ProcedureNeedsBuilder
{
    private readonly IntegrationConfiguration _configuration;
    private readonly string _procedureId;
    private readonly List<string> _faults;
    private readonly List<string> _settings = [];
    private readonly List<string> _connections = [];

    internal ProcedureNeedsBuilder(IntegrationConfiguration configuration, string procedureId, List<string> faults)
    {
        _configuration = configuration;
        _procedureId = procedureId;
        _faults = faults;
    }

    public ProcedureNeedsBuilder Setting<T>(Expression<Func<T, object?>> setting)
        where T : class
    {
        if (Property(setting) is { } property)
        {
            var name = InputSpecification.NameOf(property);
            if (typeof(T) != _configuration.SettingsType || _configuration.Settings.Find(name) is null)
                _faults.Add($"Procedure '{_procedureId}' needs the setting '{typeof(T).Name}.{property.Name}', which this module does not describe with WithSettings.");
            else
                _settings.Add(name);
        }

        return this;
    }

    public ProcedureNeedsBuilder Connection<T>(Expression<Func<T, object?>> connection)
        where T : class
    {
        if (Property(connection) is { } property)
        {
            var name = ConnectionClassReader.NameOf(property);
            if (typeof(T) != _configuration.ConnectionsType || _configuration.Connections.All(c => c.Name != name))
                _faults.Add($"Procedure '{_procedureId}' needs the connection '{typeof(T).Name}.{property.Name}', which this module does not describe with WithConnections.");
            else
                _connections.Add(name);
        }

        return this;
    }

    internal ProcedureNeeds Build() => new(_procedureId, _settings, _connections);

    private PropertyInfo? Property<T>(Expression<Func<T, object?>> selector)
    {
        var body = selector.Body is UnaryExpression { NodeType: ExpressionType.Convert } boxed ? boxed.Operand : selector.Body;
        if (body is MemberExpression { Member: PropertyInfo property, Expression: ParameterExpression })
            return property;
        _faults.Add($"Procedure '{_procedureId}' must name each need as one property, such as x => x.Database.");
        return null;
    }
}
