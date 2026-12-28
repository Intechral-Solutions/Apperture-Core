using System.Collections.Concurrent;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>
/// Everything Apperture needs to ask for a set of values and to check them. One description serves the form, the server check
/// and the running step. It needs no database, web host or sign-in, and can be saved as JSON and read back unchanged.
/// </summary>
/// <remarks>
/// A faulty description does not throw while it is being built, because only the caller knows which module and procedure it
/// belongs to. It lists its <see cref="Faults"/>, hosts refuse to start on them, and it cannot be used to check anything.
/// </remarks>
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

    /// <summary>Reads a saved specification. A faulty one is refused with every fault named.</summary>
    public static InputSpecification FromJson(string json) => InputSpecificationJson.Read(json);

    public string ToJson()
    {
        ThrowIfFaulty();
        return _json ??= InputSpecificationJson.Write(this);
    }

    public InputField? Find(string name) => _byName.GetValueOrDefault(name);

    /// <summary>
    /// Reads each value as its declared type, fills in defaults and reports every problem together. Values may be .NET values or
    /// <see cref="System.Text.Json.JsonElement"/>s.
    /// </summary>
    public InputCheckResult Check(IReadOnlyDictionary<string, object?>? values, InputCheckOptions options)
    {
        ThrowIfFaulty();
        var given = values ?? new Dictionary<string, object?>();
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        var problems = new List<InputProblem>();

        foreach (var name in given.Keys)
        {
            var field = Find(name);
            if (field is null && options.RefuseUnknown)
                problems.Add(new InputProblem(name, $"'{name}' is not an input that is accepted here."));
            else if (field is { PlatformSupplied: true } && options.RefusePlatformSupplied)
                problems.Add(new InputProblem(name, $"'{name}' is set by Apperture and cannot be given at launch."));
        }

        foreach (var field in Fields)
        {
            if (field.PlatformSupplied && options.RefusePlatformSupplied)
                continue;

            given.TryGetValue(field.Name, out var raw);
            if (!InputValueConverter.TryConvert(field.Type, raw, out var value, out var problem))
            {
                problems.Add(new InputProblem(field.Name, $"{field.DisplayName} {problem}"));
                continue;
            }

            if (field.Required && value is string text && string.IsNullOrWhiteSpace(text))
                value = null;

            if (value is null)
            {
                if (field.Default is not null && !field.PlatformSupplied)
                    result[field.Name] = field.Default;
                else if (field.Required && options.RequireValues)
                    problems.Add(new InputProblem(field.Name, $"{field.DisplayName} is required."));
                continue;
            }

            if (options.ApplyLimits && InputSpecificationRules.LimitProblem(field, value) is { } limit)
            {
                problems.Add(new InputProblem(field.Name, $"{field.DisplayName} {limit}"));
                continue;
            }

            result[field.Name] = field.Type == InputType.Choice ? InputSpecificationRules.MatchChoice(field, (string)value) ?? value : value;
        }

        return new InputCheckResult(result, problems);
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
