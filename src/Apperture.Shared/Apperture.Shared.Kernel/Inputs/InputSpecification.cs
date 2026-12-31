using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Serialization;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>
/// Everything Apperture needs to ask for a set of values and to check them. One description serves the form, the server check
/// and the running step. It needs no database, web host or sign-in, and can be saved as JSON and read back unchanged.
/// </summary>
/// <remarks>
/// A faulty description does not throw while it is being built, because only the caller knows which module and procedure it
/// belongs to. It lists its <see cref="Faults"/>, hosts refuse to start on them, and it cannot be used to check anything.
/// </remarks>
[JsonConverter(typeof(InputSpecificationJsonConverter))]
public sealed class InputSpecification : IEquatable<InputSpecification>
{
    private static readonly ConcurrentDictionary<Type, InputClassPlan> Plans = new();

    private readonly Dictionary<string, InputField> _byName = new(StringComparer.Ordinal);
    private string? _json;

    public InputSpecification(string id, int version, IEnumerable<InputField> fields)
        : this(id, version, fields, [])
    {
    }

    internal InputSpecification(string id, int version, IEnumerable<InputField> fields, IReadOnlyList<InputProblem> readerFaults)
    {
        Id = id;
        Version = version;
        Fields = fields.ToList().AsReadOnly();
        Faults = [.. readerFaults, .. InputSpecificationRules.FindFaults(this)];
        foreach (var field in Fields)
            _byName.TryAdd(field.Name ?? "", field);
    }

    public string Id { get; }

    public int Version { get; }

    /// <summary>The inputs in the order they are asked for.</summary>
    public IReadOnlyList<InputField> Fields { get; }

    /// <summary>What is wrong with this description. Empty for a usable one.</summary>
    public IReadOnlyList<InputProblem> Faults { get; }

    /// <summary>The specification that a class describes through its properties and their attributes.</summary>
    public static InputSpecification For<T>() where T : class => For(typeof(T));

    /// <inheritdoc cref="For{T}"/>
    public static InputSpecification For(Type type) => PlanFor(type).Specification;

    /// <summary>The name that a property of an input class has in a request or in storage.</summary>
    public static string NameOf(PropertyInfo property)
    {
        ArgumentNullException.ThrowIfNull(property);
        return InputClassReader.NameOf(property);
    }

    /// <summary>Reads a saved specification. A faulty one is refused with every fault named.</summary>
    public static InputSpecification FromJson(string json) => InputSpecificationJson.Read(json);

    public string ToJson()
    {
        ThrowIfFaulty();
        return _json ??= InputSpecificationJson.Write(this);
    }

    /// <summary>The same specification with only the inputs a person can fill in.</summary>
    public InputSpecification ForOperator() =>
        Fields.Any(f => f.PlatformSupplied) ? new InputSpecification(Id, Version, Fields.Where(f => !f.PlatformSupplied)) : this;

    public InputField? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>
    /// Reads each value as its declared type, fills in defaults and reports every problem together. Values may be .NET values or
    /// <see cref="System.Text.Json.JsonElement"/>s. Settings are not looked at: see <see cref="Resolve"/>.
    /// </summary>
    public InputCheckResult Check(IReadOnlyDictionary<string, object?>? values, InputCheckOptions options) =>
        Resolve(values, options, InputSources.Entered, null);

    /// <summary>
    /// Works out every value of a run and where it came from, in this order: what was given, the integration's saved setting, the
    /// default. All problems are reported together.
    /// </summary>
    /// <param name="values">What was given. Blank values count as not given.</param>
    /// <param name="options">What to check.</param>
    /// <param name="givenSource">Where the given values came from: one of <see cref="InputSources"/>.</param>
    /// <param name="savedSettings">The setting saved under a name, or null when none is saved. Null when no settings apply.</param>
    public InputCheckResult Resolve(
        IReadOnlyDictionary<string, object?>? values,
        InputCheckOptions options,
        string givenSource,
        Func<string, SavedSetting?>? savedSettings)
    {
        ThrowIfFaulty();
        var given = values ?? new Dictionary<string, object?>();
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        var problems = new List<InputProblem>();

        foreach (var name in given.Keys)
        {
            var field = Find(name);
            if (field is null && options.RefuseUnknown)
                problems.Add(new InputProblem(name, $"'{name}' is not an input that is accepted here."));
            else if (field is { PlatformSupplied: true } && options.RefusePlatformSupplied)
                problems.Add(InputProblem.SetByApperture(name));
        }

        foreach (var field in Fields)
        {
            if (field.PlatformSupplied && options.RefusePlatformSupplied)
                continue;

            given.TryGetValue(field.Name, out var raw);
            if (!field.TryRead(raw, options.ApplyLimits, out var value, out var problem))
            {
                problems.Add(problem!);
                continue;
            }

            var source = field.PlatformSupplied ? InputSources.Apperture : givenSource;
            if (field.FromSetting is not null && savedSettings is not null && (value is null || (value is string text && string.IsNullOrWhiteSpace(text))))
            {
                value = null;
                if (savedSettings(field.FromSetting) is { } saved)
                {
                    source = InputSources.Setting;
                    var reason = saved.Problem;
                    if (reason is null && !field.TryRead(saved.Value, out value, out var unreadable))
                        reason = unreadable!.Message;
                    if (reason is not null)
                    {
                        problems.Add(new InputProblem(field.Name, $"{field.DisplayName} comes from the setting '{field.FromSetting}', whose saved value cannot be used. {reason}"));
                        continue;
                    }
                }
            }

            if (value is null)
            {
                if (field.Default is not null && !field.PlatformSupplied)
                {
                    result[field.Name] = field.Default;
                    sources[field.Name] = InputSources.Default;
                }
                else if (field.Required && options.RequireValues)
                    problems.Add(new InputProblem(field.Name, $"{field.DisplayName} is required."));
                continue;
            }

            result[field.Name] = value;
            sources[field.Name] = source;
        }

        return new InputCheckResult(result, problems) { Sources = sources };
    }

    public bool Equals(InputSpecification? other) =>
        ReferenceEquals(this, other)
        || (other is not null && Faults.Count == 0 && other.Faults.Count == 0 && string.Equals(ToJson(), other.ToJson(), StringComparison.Ordinal));

    public override bool Equals(object? obj) => Equals(obj as InputSpecification);

    public override int GetHashCode() => HashCode.Combine(Id, Version, Fields.Count);

    internal static InputClassPlan PlanFor(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Plans.GetOrAdd(type, InputClassReader.Read);
    }

    internal void ThrowIfFaulty()
    {
        if (Faults.Count > 0)
        {
            throw new InputSpecificationException(
                $"The input specification '{Id}' is faulty. " + string.Join(" ", Faults.Select(f => f.Message)),
                Faults);
        }
    }
}
