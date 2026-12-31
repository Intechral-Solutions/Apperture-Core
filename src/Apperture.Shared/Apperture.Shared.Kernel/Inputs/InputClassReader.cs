using System.Collections;
using System.Globalization;
using System.Net.Mail;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>A class read once: its specification, and which property receives each input.</summary>
internal sealed record InputClassPlan(
    InputSpecification Specification,
    IReadOnlyList<(InputField Field, PropertyInfo Property)> Bindings,
    IReadOnlyList<InputProblem> ReaderFaults);

/// <summary>Reads an input class. Every fault becomes part of the specification, so that all of them can be reported together.</summary>
internal static class InputClassReader
{
    public static InputClassPlan Read(Type type) => Read(type, isRow: false);

    /// <summary>A class whose properties are the columns of a table.</summary>
    public static InputClassPlan ReadRow(Type type) => Read(type, isRow: true);

    private static InputClassPlan Read(Type type, bool isRow)
    {
        var faults = new List<InputProblem>();
        var bindings = new List<(InputField Field, PropertyInfo Property)>();
        var settings = new Dictionary<string, InputField>(StringComparer.Ordinal);
        var spec = type.GetCustomAttribute<InputSpecAttribute>();

        var sample = CreateSample(type, faults);
        if (sample is not null)
        {
            var nullability = new NullabilityInfoContext();
            foreach (var property in InputProperties(type, faults))
            {
                if (ReadField(property, sample, nullability, faults, settings, isRow) is { } field)
                    bindings.Add((field, property));
            }
        }

        var id = IdOf(type);
        IReadOnlyList<InputField> fields = bindings.Select(b => b.Field).ToList();
        IReadOnlyList<InputGroup> groups = [];
        var version = spec?.Version ?? 1;
        var before = fields.ToDictionaryByName();
        var file = isRow ? null : InputFiles.Find(type.Assembly, id);
        if (file is { } found)
        {
            (fields, groups) = InputFile.Apply(id, version, fields, found.Json, found.Name, faults);
            bindings = bindings.Select((b, i) => (fields[i], b.Property)).ToList();
        }

        // Compared last, because a file may have made the input stricter than its setting.
        foreach (var field in fields)
        {
            if (!settings.TryGetValue(field.Name, out var setting))
                continue;
            var own = before.GetValueOrDefault(field.Name)?.FindSettingFaults(setting) ?? [];
            faults.AddRange(field.FindSettingFaults(setting)
                .Select(m => new InputProblem(field.Name, own.Contains(m) ? m : $"The input file '{file?.Name}' has a fault. {m}")));
        }

        var rowClasses = bindings.Where(b => b.Field.Type == InputType.Rows).Select(b => InputCollectionTypes.ElementOf(b.Property.PropertyType)!).ToList();
        return new InputClassPlan(
            new InputSpecification(id, version, fields, groups, faults, rulesChecked: file is not null) { Class = type, RowClasses = rowClasses },
            bindings,
            faults);
    }

    /// <summary>The first of each name. Names used twice are reported by the rules.</summary>
    private static Dictionary<string, InputField> ToDictionaryByName(this IEnumerable<InputField> fields) =>
        fields.GroupBy(f => f.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

    private static string IdOf(Type type) => type.GetCustomAttribute<InputSpecAttribute>()?.Id ?? type.FullName ?? type.Name;

    /// <summary>The id of every class in an assembly that could describe inputs.</summary>
    public static IReadOnlySet<string> IdsIn(Assembly assembly) =>
        InputFiles.ClassesIn(assembly, out _).Select(IdOf).ToHashSet(StringComparer.Ordinal);

    /// <summary>A fresh instance shows the starting value of each property, which is the default the author wrote.</summary>
    private static object? CreateSample(Type type, List<InputProblem> faults)
    {
        if (type.IsAbstract || !type.IsClass || type.ContainsGenericParameters || type.GetConstructor(Type.EmptyTypes) is null)
        {
            faults.Add(new InputProblem("", $"'{type.Name}' cannot describe inputs. It must be a class with a public constructor that takes no arguments."));
            return null;
        }

        try
        {
            return Activator.CreateInstance(type);
        }
        catch (TargetInvocationException ex)
        {
            faults.Add(new InputProblem("", $"'{type.Name}' cannot describe inputs. Its constructor failed: {ex.InnerException?.Message}"));
            return null;
        }
    }

    private static IEnumerable<PropertyInfo> InputProperties(Type type, List<InputProblem> faults)
    {
        // A marked property that is not public would otherwise be left out without a word.
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var property in current.GetProperties(Hidden).Where(p => p.IsDefined(typeof(InputAttribute), inherit: false)))
            {
                if (property.GetAccessors().All(a => a.IsStatic))
                    faults.Add(new InputProblem(NameOf(property), $"Input '{NameOf(property)}' cannot be used, because its property is not a public instance property."));
            }
        }

        // Base classes first, then the order in the source file.
        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetIndexParameters().Length == 0)
            .OrderBy(p => Depth(p.DeclaringType))
            .ThenBy(p => p.MetadataToken);

        foreach (var property in properties)
        {
            if (property.SetMethod is { IsPublic: true } && property.GetMethod is null)
                faults.Add(new InputProblem(NameOf(property), $"Input '{NameOf(property)}' cannot be described, because its property has no getter to read its starting value from."));
            else if (property.SetMethod is { IsPublic: true })
                yield return property;
            else if (property.IsDefined(typeof(InputAttribute)))
                faults.Add(new InputProblem(NameOf(property), $"Input '{NameOf(property)}' cannot be filled in, because its property has no public setter."));
        }
    }

    /// <param name="property">The property that receives the input.</param>
    /// <param name="sample">A fresh instance of its class.</param>
    /// <param name="nullability">Tells whether the property may be null.</param>
    /// <param name="faults">Receives what is wrong.</param>
    /// <param name="settings">Receives the setting that the input takes its value from.</param>
    /// <param name="isRow">The property is a column of a table.</param>
    private static InputField? ReadField(
        PropertyInfo property,
        object sample,
        NullabilityInfoContext nullability,
        List<InputProblem> faults,
        Dictionary<string, InputField> settings,
        bool isRow)
    {
        var name = NameOf(property);
        var input = property.GetCustomAttribute<InputAttribute>();
        var range = property.GetCustomAttribute<InputRangeAttribute>();
        var length = property.GetCustomAttribute<InputLengthAttribute>();
        var choices = property.GetCustomAttribute<InputChoicesAttribute>();
        var valueType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;

        var items = property.GetCustomAttribute<InputItemsAttribute>();
        var money = property.GetCustomAttribute<InputMoneyAttribute>();
        // A list is described by the type of its values.
        var element = InputCollectionTypes.ElementOf(valueType);
        var oneType = element ?? valueType;
        var one = TypeOf(oneType, input?.LongText == true, choices is not null, money is not null);
        InputClassPlan? row = null;
        if (element is not null && one is null && !isRow && CanDescribeRow(element))
            row = InputSpecification.RowPlanFor(element);

        InputType? found = element is null ? one
            : isRow ? null
            : row is not null ? InputType.Rows
            : one == InputType.Choice ? InputType.SeveralChoices
            : one is { } listed && InputStructures.CanBeListed(listed) ? InputType.List : null;
        if (found is not { } type)
        {
            faults.Add(new InputProblem(name, $"Input '{name}' has the type {valueType.Name}, which is not supported{(isRow ? " in a table" : "")}.{Hint(oneType)}"));
            return null;
        }

        if (row is not null)
            faults.AddRange(row.ReaderFaults.Select(f => new InputProblem(name, $"Input '{name}' has a faulty column. {f.Message}")));

        if (input?.LongText == true && type != InputType.LongText)
            faults.Add(new InputProblem(name, $"Input '{name}' asks for long text, but it is not plain text."));
        if (money is not null && one != InputType.Money)
            faults.Add(new InputProblem(name, $"Input '{name}' has a currency, which only a decimal property supports."));
        if (choices is not null && one != InputType.Choice)
            faults.Add(new InputProblem(name, $"Input '{name}' lists choices, which only a text property supports."));
        if (choices is not null && oneType.IsEnum)
            faults.Add(new InputProblem(name, $"Input '{name}' lists choices, but its enum already does."));

        var mandatory = property.IsDefined(typeof(RequiredMemberAttribute));
        var canBeNull = Nullable.GetUnderlyingType(property.PropertyType) is not null
            || (!property.PropertyType.IsValueType && nullability.Create(property).WriteState != NullabilityState.NotNull);
        if (mandatory && input?.Optional == true)
            faults.Add(new InputProblem(name, $"Input '{name}' is marked both required and optional."));

        // An untouched starting value (0, or an empty text) is not a default: the author did not choose it, so the operator must.
        object? startingValue = null;
        object? start = null;
        try
        {
            startingValue = mandatory ? null : property.GetValue(sample);
            // This reads the properties of a default row, which can fail too.
            start = Canonical(startingValue);
        }
        catch (TargetInvocationException ex)
        {
            faults.Add(new InputProblem(name, $"Input '{name}' cannot be described, because reading its starting value failed: {ex.InnerException?.Message}"));
        }

        var isEmpty = start is string { Length: 0 } or InputList { Count: 0 };
        var untouched = (isEmpty && type != InputType.Secret)
            || (start is not null && !canBeNull && valueType.IsValueType && Equals(startingValue, Activator.CreateInstance(valueType)));
        var optional = canBeNull || input?.Optional == true || type == InputType.YesNo;
        var @default = untouched && (!optional || isEmpty) ? null : start;
        var setting = LinkedSetting(property, name, faults);

        // An input that states no default of its own takes the setting's, so the description alone says what a run will use.
        if (@default is null && setting is { Type: not InputType.Secret } && setting.Type == type)
            @default = setting.Default;

        var field = new InputField
        {
            Name = name,
            Type = type,
            Label = input?.Label ?? Words(property.Name),
            Help = input?.Help,
            Required = (mandatory || !optional) && @default is null,
            Default = @default,
            Min = Limit(name, oneType, one ?? type, range?.Min, "smallest", faults) ?? NarrowestWhole(oneType, "MinValue"),
            Max = Limit(name, oneType, one ?? type, range?.Max, "largest", faults) ?? NarrowestWhole(oneType, "MaxValue"),
            MinLength = length is { Min: not 0 } ? length.Min : null,
            MaxLength = length?.Max,
            Currency = money?.Currency,
            Decimals = money?.Decimals,
            ItemType = type == InputType.List ? one : null,
            MinItems = items is { Min: not 0 } ? items.Min : null,
            MaxItems = items?.Max,
            Columns = row?.Specification.Fields ?? [],
            Choices = oneType.IsEnum
                ? Enum.GetNames(oneType).Select(n => new InputChoice(n)).ToList()
                : one == InputType.Choice ? choices!.Values.Select(v => new InputChoice(v)).ToList() : [],
            PlatformSupplied = input?.PlatformSupplied == true,
            FromSetting = setting?.Name,
        };
        if (setting is not null)
            settings[name] = setting;
        return field;
    }

    /// <summary>The setting that an input names, read from its class without following any link that class may hold itself.</summary>
    private static InputField? LinkedSetting(PropertyInfo property, string name, List<InputProblem> faults)
    {
        if (property.GetCustomAttribute<FromSettingAttribute>() is not { } link)
            return null;

        // Reported when the settings class is used itself. Here it only means that there is nothing to link to.
        var ignored = new List<InputProblem>();
        var target = link.Settings?.GetProperty(link.Property ?? "", BindingFlags.Public | BindingFlags.Instance);
        var sample = target is null || target.IsDefined(typeof(FromSettingAttribute)) ? null : CreateSample(link.Settings!, ignored);
        var setting = sample is null ? null : ReadField(target!, sample, new NullabilityInfoContext(), ignored, [], isRow: false);
        if (setting is not null)
        {
            if (InputFiles.Find(link.Settings!.Assembly, IdOf(link.Settings)) is { } file)
                setting = InputFile.ApplyToOne(setting, file.Json, file.Name);
        }

        if (setting is null)
            faults.Add(new InputProblem(name, $"Input '{name}' takes its value from the setting '{link.Settings?.Name}.{link.Property}', which is not a setting that can be read."));
        return setting;
    }

    /// <summary>A plain class of the module. The types of .NET itself are never a row.</summary>
    private static bool CanDescribeRow(Type type) =>
        type is { IsClass: true, IsAbstract: false, IsArray: false } && type.Namespace is not "System" && type.Namespace?.StartsWith("System.", StringComparison.Ordinal) != true
        && type != typeof(SecretInput) && type.GetConstructor(Type.EmptyTypes) is not null;

    private static InputType? TypeOf(Type type, bool longText, bool hasChoices, bool isMoney)
    {
        if (type == typeof(string))
            return hasChoices ? InputType.Choice : longText ? InputType.LongText : InputType.Text;
        if (type == typeof(long) || type == typeof(int) || type == typeof(short) || type == typeof(byte))
            return InputType.WholeNumber;
        if (type == typeof(decimal))
            return isMoney ? InputType.Money : InputType.Decimal;
        if (type == typeof(bool))
            return InputType.YesNo;
        if (type == typeof(DateOnly))
            return InputType.Date;
        if (type == typeof(TimeOnly))
            return InputType.Time;
        if (type == typeof(DateTimeOffset))
            return InputType.DateTime;
        if (type == typeof(TimeSpan))
            return InputType.Duration;
        if (type == typeof(Uri))
            return InputType.WebAddress;
        if (type == typeof(MailAddress))
            return InputType.EmailAddress;
        if (type == typeof(TimeZoneInfo))
            return InputType.TimeZone;
        if (type == typeof(SecretInput))
            return InputType.Secret;
        return type.IsEnum && !type.IsDefined(typeof(FlagsAttribute)) ? InputType.Choice : null;
    }

    private static string Hint(Type type)
    {
        if (type == typeof(double) || type == typeof(float))
            return " Use decimal, which keeps the exact value.";
        if (type == typeof(System.DateTime))
            return " Use DateTimeOffset for a moment, or DateOnly for a date.";
        return "";
    }

    /// <summary>A smaller whole-number property cannot hold every whole number, so its own limits apply.</summary>
    private static object? NarrowestWhole(Type type, string field) =>
        type == typeof(int) || type == typeof(short) || type == typeof(byte)
            ? Convert.ToInt64(type.GetField(field)!.GetValue(null), CultureInfo.InvariantCulture)
            : null;

    private static object? Limit(string name, Type valueType, InputType type, string? text, string which, List<InputProblem> faults)
    {
        if (text is null)
            return null;
        if (!type.HasRange())
        {
            faults.Add(new InputProblem(name, $"Input '{name}' has a {which} value, which this type of input does not support."));
            return null;
        }

        if (InputValueConverter.TryConvert(type, text, out var value, out var problem) && value is not null)
        {
            if (value is long whole && (whole < (long?)NarrowestWhole(valueType, "MinValue") || whole > (long?)NarrowestWhole(valueType, "MaxValue")))
                faults.Add(new InputProblem(name, $"Input '{name}' has a {which} value of {whole}, which its type {valueType.Name} cannot hold. Use a larger type, such as long."));
            return value;
        }

        faults.Add(new InputProblem(name, $"Input '{name}' has a {which} value of '{text}', which {problem ?? "must not be blank."}"));
        return null;
    }

    private static object? Canonical(object? value) =>
        value switch
        {
            int or short or byte => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            Enum => value.ToString(),
            Uri address => address.OriginalString,
            TimeZoneInfo zone => zone.Id,
            MailAddress address => address.Address,
            // Reported as a fault: a secret has no default.
            SecretInput => "",
            string => value,
            IEnumerable list => new InputList(list.Cast<object?>().Select(CanonicalItem).OfType<object>()),
            _ => value,
        };

    private static object? CanonicalItem(object? item) =>
        item is null || !CanDescribeRow(item.GetType())
            ? Canonical(item)
            : new InputRow(InputSpecification.RowPlanFor(item.GetType()).Bindings
                // An empty cell takes the default of its column, as it does when an operator leaves it empty.
                .Select(b => (b.Field.Name, Value: Canonical(b.Property.GetValue(item)) is { } cell and not "" ? cell : b.Field.Default))
                // A name that is used twice is reported by the rules.
                .DistinctBy(c => c.Name, StringComparer.Ordinal)
                .ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal));

    public static string NameOf(PropertyInfo property) =>
        property.GetCustomAttribute<InputAttribute>()?.Name ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);

    private static string Words(string name)
    {
        var words = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var startsWord = i > 0 && char.IsUpper(name[i]) && !char.IsUpper(name[i - 1]);
            if (startsWord)
                words.Append(' ');
            words.Append(startsWord && (i + 1 == name.Length || !char.IsUpper(name[i + 1])) ? char.ToLowerInvariant(name[i]) : name[i]);
        }

        return words.ToString();
    }

    private static int Depth(Type? type) => type?.BaseType is null ? 0 : 1 + Depth(type.BaseType);
}
