using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json.Serialization;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>Inputs that belong together on a form, by name.</summary>
public sealed record InputGroup(string Title, IReadOnlyList<string> Fields, string? Help = null);

/// <summary>One part of a form. The title is null when the form is not divided.</summary>
public sealed record InputSection(string? Title, string? Help, IReadOnlyList<InputField> Fields);

/// <summary>Where one input stands on a page that shows each on its own: its section, and its place among all inputs.</summary>
public sealed record InputPlacement(string Title, string? Help, int Order);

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
    private static readonly ConcurrentDictionary<Type, InputClassPlan> RowPlans = new();

    private readonly Dictionary<string, InputField> _byName = new(StringComparer.Ordinal);
    private string? _json;

    /// <param name="id">The name of the description.</param>
    /// <param name="version">Raised when saved values may no longer fit.</param>
    /// <param name="fields">The inputs.</param>
    /// <param name="groups">Titles for the form. Grouped inputs come first, in the order of the groups.</param>
    public InputSpecification(string id, int version, IEnumerable<InputField> fields, IEnumerable<InputGroup>? groups = null)
        : this(id, version, fields, groups ?? [], [], rulesChecked: false)
    {
    }

    /// <param name="id">The name of the description.</param>
    /// <param name="version">Raised when saved values may no longer fit.</param>
    /// <param name="fields">The inputs.</param>
    /// <param name="groups">Titles for the form.</param>
    /// <param name="readerFaults">What was wrong with the class or the text that this was read from.</param>
    /// <param name="rulesChecked">What the general rules find is among <paramref name="readerFaults"/> already.</param>
    internal InputSpecification(string id, int version, IEnumerable<InputField> fields, IEnumerable<InputGroup> groups, IReadOnlyList<InputProblem> readerFaults, bool rulesChecked)
    {
        Id = id;
        Version = version;
        Groups = groups.ToList().AsReadOnly();
        Fields = InGroupOrder(fields.ToList()).AsReadOnly();
        Faults = rulesChecked ? [.. readerFaults] : [.. readerFaults, .. InputSpecificationRules.FindFaults(this)];
        foreach (var field in Fields)
            _byName.TryAdd(field.Name ?? "", field);
    }

    public string Id { get; }

    public int Version { get; }

    /// <summary>The inputs in the order they are asked for.</summary>
    public IReadOnlyList<InputField> Fields { get; }

    /// <summary>How the form groups the inputs. Empty when it shows one list.</summary>
    public IReadOnlyList<InputGroup> Groups { get; }

    /// <summary>
    /// The form from top to bottom. Inputs that no group names come last under "Other", so that a new input is never left out by
    /// mistake. Without groups there is one section without a title.
    /// </summary>
    public IReadOnlyList<InputSection> Sections
    {
        get
        {
            if (Groups.Count == 0)
                return [new InputSection(null, null, Fields)];
            var sections = Groups.Select(g => new InputSection(g.Title, g.Help, g.Fields.Select(Find).OfType<InputField>().ToList())).ToList();
            var rest = Fields.Where(f => !Groups.Any(g => g.Fields.Contains(f.Name))).ToList();
            if (rest.Count > 0)
                sections.Add(new InputSection(RestTitle, null, rest));
            return sections;
        }
    }

    /// <summary>The title above the inputs that no group names.</summary>
    internal const string RestTitle = "Other";

    /// <summary>The class that this was read from. Null when it was made in another way.</summary>
    internal Type? Class { get; init; }

    /// <summary>The classes that describe the columns of its tables.</summary>
    internal IReadOnlyList<Type> RowClasses { get; init; } = [];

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

    /// <summary>
    /// The same specification with the groups, wording and tighter limits of an input file. What is wrong with the file is among
    /// the <see cref="Faults"/> of the result.
    /// </summary>
    /// <param name="json">The text of the file.</param>
    /// <param name="fileName">What the faults call it.</param>
    public InputSpecification WithFile(string json, string fileName)
    {
        ThrowIfFaulty();
        var faults = new List<InputProblem>();
        var (fields, groups) = InputFile.Apply(Id, Version, Fields, json, fileName, faults);
        return new InputSpecification(Id, Version, fields, groups, faults, rulesChecked: true) { Class = Class, RowClasses = RowClasses };
    }

    public string ToJson()
    {
        ThrowIfFaulty();
        return _json ??= InputSpecificationJson.Write(this);
    }

    /// <summary>The same specification with only the inputs a person can fill in.</summary>
    public InputSpecification ForOperator() =>
        Fields.Any(f => f.PlatformSupplied)
            ? new InputSpecification(
                Id,
                Version,
                Fields.Where(f => !f.PlatformSupplied),
                Groups.Select(g => g with { Fields = g.Fields.Where(n => Find(n) is { PlatformSupplied: false }).ToList() }).Where(g => g.Fields.Count > 0))
            {
                Class = Class,
                RowClasses = RowClasses,
            }
            : this;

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
            if (!field.TryRead(raw, options, out var value, out var problem))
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

    /// <summary>Problems are then reported from the top of the form to the bottom.</summary>
    private List<InputField> InGroupOrder(List<InputField> fields)
    {
        var order = Groups.SelectMany(g => g.Fields).ToList();
        return fields.OrderBy(f => order.IndexOf(f.Name) is var at and >= 0 ? at : int.MaxValue).ToList();
    }

    /// <summary>A class that describes the columns of a table.</summary>
    internal static InputClassPlan RowPlanFor(Type type) => RowPlans.GetOrAdd(type, InputClassReader.ReadRow);

    internal static InputClassPlan PlanFor(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return Plans.GetOrAdd(type, InputClassReader.Read);
    }

    public void ThrowIfFaulty()
    {
        if (Faults.Count > 0)
        {
            throw new InputSpecificationException(
                $"The input specification '{Id}' is faulty. " + string.Join(" ", Faults.Select(f => f.Message)),
                Faults);
        }
    }
}
