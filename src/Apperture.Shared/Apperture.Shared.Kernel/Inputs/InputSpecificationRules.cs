using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>What makes a definition usable, and what makes a value acceptable to it.</summary>
internal static class InputSpecificationRules
{
    /// <summary>The worker passes its own keys to steps under this prefix, so no input may use it.</summary>
    private const string ReservedPrefix = "__";

    private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant);

    public static IEnumerable<InputProblem> FindFaults(InputSpecification spec)
    {
        if (string.IsNullOrWhiteSpace(spec.Id))
            yield return new InputProblem("", "An input specification needs an id.");
        if (spec.Version < 1)
            yield return new InputProblem("", "The version of an input specification must be 1 or higher.");
        foreach (var fault in FieldListFaults(spec.Fields))
            yield return fault;
        foreach (var fault in GroupFaults(spec))
            yield return new InputProblem("", fault);
    }

    private static IEnumerable<InputProblem> FieldListFaults(IReadOnlyList<InputField> fields)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            var name = field.Name ?? "";
            if (name.StartsWith(ReservedPrefix, StringComparison.Ordinal))
                yield return Fault("uses a name that starts with '__', which is reserved for Apperture.");
            else if (!NamePattern.IsMatch(name))
                yield return Fault("has a name that is not usable. Start with a letter and use only letters, digits, '.', '_' and '-'.");
            if (!seen.Add(name))
                yield return Fault("is declared more than once. Names that differ only in capital letters count as the same.");

            foreach (var fault in FaultsApartFromName(field))
                yield return fault;

            InputProblem Fault(string message) => new(name, $"Input '{name}' {message}");
        }
    }

    /// <summary>What is wrong with an input on its own, whatever it is called.</summary>
    public static IEnumerable<InputProblem> FaultsApartFromName(InputField field)
    {
        var name = field.Name ?? "";
        var messages = Enum.IsDefined(field.Type) ? FieldFaults(field) : ["has a type that Apperture does not know."];
        return messages.Select(message => new InputProblem(name, $"Input '{name}' {message}"));
    }

    private static IEnumerable<string> GroupFaults(InputSpecification spec)
    {
        var grouped = new HashSet<string>(StringComparer.Ordinal);
        var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in spec.Groups)
        {
            if (string.IsNullOrWhiteSpace(group.Title))
                yield return "A group of inputs has no title.";
            else if (string.Equals(group.Title.Trim(), InputSpecification.RestTitle, StringComparison.OrdinalIgnoreCase))
                yield return $"A group has the title '{InputSpecification.RestTitle}', which stands above the inputs that no group names. Leave them out of the groups, or choose another title.";
            else if (!titles.Add(group.Title.Trim()))
                yield return $"Two groups have the title '{group.Title}'.";
            if (group.Fields.Count == 0)
                yield return $"The group '{group.Title}' has no inputs.";
            foreach (var name in group.Fields)
            {
                if (spec.Fields.All(f => f.Name != name))
                    yield return $"The group '{group.Title}' names the input '{name}', which does not exist.";
                else if (!grouped.Add(name))
                    yield return $"The input '{name}' is in a group more than once.";
            }
        }
    }

    /// <summary>The value the definition writes for what was given, ignoring capital letters. Null when it is not a choice.</summary>
    public static string? MatchChoice(InputField field, string value) =>
        field.Choices.FirstOrDefault(c => string.Equals(c.Value, value.Trim(), StringComparison.OrdinalIgnoreCase))?.Value;

    /// <summary>Why a value of the right type is still not acceptable, or null.</summary>
    public static string? LimitProblem(InputField field, object value)
    {
        if (field.Type == InputType.Choice)
            return MatchChoice(field, (string)value) is null ? $"must be one of: {string.Join(", ", field.Choices.Select(c => c.Value))}." : null;

        if (field.Type is InputType.WebAddress or InputType.TimeZone or InputType.EmailAddress)
            return null;

        if (value is string text)
        {
            if (field.MaxLength is { } max && text.Length > max)
                return $"must be {max} characters or fewer.";
            // Nothing entered is the same as leaving an optional input out.
            if (field.MinLength is { } min && text.Length > 0 && text.Length < min)
                return $"must be at least {min} characters.";
            return null;
        }

        if (field.Min is not null && Compare(value, field.Min) < 0)
            return $"must be {Show(field.Min)} or more.";
        if (field.Max is not null && Compare(value, field.Max) > 0)
            return $"must be {Show(field.Max)} or less.";
        if (field is { Type: InputType.Money, Decimals: { } decimals } && value is decimal amount && decimal.Round(amount, decimals) != amount)
            return decimals == 0 ? "must be an amount without decimals." : $"must have {decimals} decimals or fewer.";
        return null;
    }

    /// <summary>Why <paramref name="input"/> cannot take its value from <paramref name="setting"/>.</summary>
    public static IEnumerable<string> SettingFaults(InputField input, InputField setting)
    {
        if (setting.Type == InputType.Secret)
        {
            yield return $"takes its value from the setting '{setting.Name}', which is a secret. A run keeps the values it was started with, so read the secret in the step.";
            yield break;
        }

        if (setting.Type != input.Type || setting.ItemType != input.ItemType)
        {
            yield return $"takes its value from the setting '{setting.Name}', which has another type.";
            yield break;
        }

        if (setting.Currency != input.Currency)
            yield return $"takes its value from the setting '{setting.Name}', which has another currency.";

        if (!setting.Columns.Select(c => c.Name).Order(StringComparer.Ordinal).SequenceEqual(input.Columns.Select(c => c.Name).Order(StringComparer.Ordinal)))
        {
            yield return $"takes its value from the setting '{setting.Name}', which has other columns.";
            yield break;
        }

        foreach (var column in input.Columns)
        {
            var source = setting.Columns.First(c => c.Name == column.Name);
            if (column.Required && !source.Required)
                yield return $"takes its value from the setting '{setting.Name}', whose column '{column.Name}' may be empty. The input requires it.";
            foreach (var fault in SettingFaults(column, source))
                yield return $"takes its value from the setting '{setting.Name}', but its column '{column.Name}' {fault}";
        }

        // A saved setting must never be refused by the input it fills.
        if (WiderBelow(input.Min, setting.Min) || WiderAbove(input.Max, setting.Max)
            || (input.MinLength is { } min && (setting.MinLength ?? 0) < min)
            || (input.MaxLength is { } max && (setting.MaxLength ?? int.MaxValue) > max)
            || (input.MinItems is { } fewest && (setting.MinItems ?? 0) < fewest)
            || (input.MaxItems is { } most && (setting.MaxItems ?? int.MaxValue) > most)
            || (input.Decimals is { } decimals && setting.Decimals > decimals))
        {
            yield return $"takes its value from the setting '{setting.Name}', which allows values that the input refuses. Give both the same limits.";
        }

        if (input.Type is InputType.Choice or InputType.SeveralChoices && setting.Choices.FirstOrDefault(c => MatchChoice(input, c.Value) is null) is { } extra)
            yield return $"takes its value from the setting '{setting.Name}', whose choice '{extra.Value}' the input does not have.";

        if (setting.Default is not null && !Equals(setting.Default, input.Default))
            yield return $"takes its value from the setting '{setting.Name}', but their defaults differ. Give the input the same default or none.";

        static bool WiderBelow(object? input, object? setting) => input is not null && (setting is null || Compare(setting, input) < 0);
        static bool WiderAbove(object? input, object? setting) => input is not null && (setting is null || Compare(setting, input) > 0);
    }

    private static IEnumerable<string> FieldFaults(InputField field)
    {
        foreach (var fault in StructureFaults(field))
            yield return fault;
        // The limits of a list are those of its values.
        if (field.Type == InputType.List)
        {
            if (field.ItemType is { } type && Enum.IsDefined(type) && InputStructures.CanBeListed(type))
            {
                foreach (var fault in FieldFaults(field.Item!))
                    yield return fault;
            }

            foreach (var fault in OwnFaults(field with { Min = null, Max = null, MinLength = null, MaxLength = null, Currency = null, Decimals = null }, field))
                yield return fault;
            yield break;
        }

        foreach (var fault in OwnFaults(field, field))
            yield return fault;
    }

    /// <summary>What only some types have: a currency, a type for each value, a number of values, and columns.</summary>
    private static IEnumerable<string> StructureFaults(InputField field)
    {
        if (field.Type == InputType.Money)
        {
            if (field.Currency is not { Length: 3 } || !field.Currency.All(char.IsAsciiLetterUpper))
                yield return "is an amount of money, so it needs a currency of three capital letters, such as USD.";
            if (field.Decimals is null or < 0 or > 6)
                yield return "is an amount of money, so it needs a number of decimals from 0 to 6.";
        }
        // Those of a list are looked at with its values.
        else if (field.Type != InputType.List && (field.Currency is not null || field.Decimals is not null))
        {
            yield return "has a currency or a number of decimals, which only money supports.";
        }

        if (field.Type == InputType.List && (field.ItemType is not { } type || !Enum.IsDefined(type) || !InputStructures.CanBeListed(type)))
            yield return $"is a list of {(field.ItemType is { } listed && Enum.IsDefined(listed) ? listed.Token() : "nothing")}, which is not supported. Use rows for values that need more than one line.";
        if (field.Type != InputType.List && field.ItemType is not null)
            yield return "has a type for each value, which only a list supports.";

        if (!field.Type.IsStructured())
        {
            if (field.MinItems is not null || field.MaxItems is not null)
                yield return "has a number of values, which only a list, several choices and rows support.";
        }
        else if (field.MinItems is < 1 || field.MaxItems is < 1 or > InputStructures.Most)
        {
            yield return $"has a number of values that is not from 1 to {InputStructures.Most}.";
        }
        else if (field.MinItems > field.MaxItems)
        {
            yield return $"can never be valid: it needs {field.MinItems} {InputStructures.Noun(field, 2)} and allows {field.MaxItems}.";
        }
        else if (field.Type == InputType.SeveralChoices && field.MinItems > field.Choices.Count)
        {
            yield return $"can never be valid: it needs {field.MinItems} choices and lists {field.Choices.Count}.";
        }

        if (field.Type != InputType.Rows)
        {
            if (field.Columns.Count > 0)
                yield return "has columns, which only rows support.";
            yield break;
        }

        if (field.Columns.Count == 0)
            yield return "is a table without columns.";
        foreach (var column in field.Columns.Where(c => Enum.IsDefined(c.Type)))
        {
            if (!InputStructures.CanBeColumn(column.Type))
                yield return $"has the column '{column.Name}', whose type {column.Type.Token()} a table does not support.";
            if (column.PlatformSupplied || column.FromSetting is not null)
                yield return $"has the column '{column.Name}', which is supplied by Apperture or by a setting. Only a whole input can be.";
        }

        foreach (var fault in FieldListFaults(field.Columns))
            yield return $"has a faulty column. {fault.Message}";
    }

    /// <summary>False when the rules for each value of a list, or for each column, are faulty. No value can be read by them then.</summary>
    internal static bool CanReadValues(InputField field) =>
        field.Type switch
        {
            InputType.List => field.ItemType is { } type && Enum.IsDefined(type) && InputStructures.CanBeListed(type) && !FieldFaults(field.Item!).Any(),
            InputType.Rows => field.Columns.Count > 0 && !FieldListFaults(field.Columns).Any(),
            _ => true,
        };

    /// <param name="field">The input without what belongs to each of its values.</param>
    /// <param name="whole">The input as it was declared, for the check of its default.</param>
    private static IEnumerable<string> OwnFaults(InputField field, InputField whole)
    {
        var valueType = field.Type.ValueType();
        var limitsUsable = true;

        if (field.FromSetting is not null)
        {
            if (string.IsNullOrWhiteSpace(field.FromSetting))
                yield return "takes its value from a setting without a name.";
            if (field.PlatformSupplied)
                yield return "takes its value from a setting, but Apperture supplies it. Choose one.";
        }

        if ((field.Min is not null || field.Max is not null) && !field.Type.HasRange())
        {
            limitsUsable = false;
            yield return "has a smallest or largest value, which this type of input does not support.";
        }
        else if ((field.Min is not null && field.Min.GetType() != valueType) || (field.Max is not null && field.Max.GetType() != valueType))
        {
            limitsUsable = false;
            yield return "has a smallest or largest value of the wrong type.";
        }
        else if (field.Min is not null && field.Max is not null && Compare(field.Min, field.Max) > 0)
        {
            limitsUsable = false;
            yield return $"can never be valid: its smallest value {Show(field.Min)} is above its largest value {Show(field.Max)}.";
        }

        if ((field.MinLength is not null || field.MaxLength is not null) && !field.Type.IsText())
        {
            limitsUsable = false;
            yield return "has a length limit, which only text supports.";
        }
        else if (field.MinLength is < 0 || field.MaxLength is < 1)
        {
            limitsUsable = false;
            yield return "has a length limit that no text can meet.";
        }
        else if (field.MinLength > field.MaxLength)
        {
            limitsUsable = false;
            yield return $"can never be valid: its shortest length {field.MinLength} is above its longest length {field.MaxLength}.";
        }

        if (field.Type is InputType.Choice or InputType.SeveralChoices)
        {
            if (field.Choices.Count == 0)
            {
                limitsUsable = false;
                yield return "is a choice with nothing to choose from.";
            }
            else if (field.Choices.Any(c => string.IsNullOrWhiteSpace(c.Value) || c.Value != c.Value.Trim()))
            {
                limitsUsable = false;
                yield return "has a choice that is blank or starts or ends with a space.";
            }
            else if (field.Choices.GroupBy(c => c.Value, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } repeated)
            {
                limitsUsable = false;
                yield return $"lists the choice '{repeated.Key}' more than once.";
            }
        }
        else if (field.Choices.Count > 0)
        {
            yield return "lists choices, which only a choice input supports.";
        }

        if (field.Default is null)
            yield break;

        if (field.Type == InputType.Secret)
        {
            yield return "is a secret and has a default. A secret can never be written in code.";
            yield break;
        }

        if (field.Required)
            yield return "is required and also has a default, so it would never be asked for. Choose one.";
        if (field.Default.GetType() != valueType)
            yield return "has a default of the wrong type.";
        else if (field.Type.IsStructured())
        {
            if (limitsUsable && CanReadValues(whole) && !whole.TryReadValue(field.Default, InputCheckOptions.Launch, out _, out var unusable))
                yield return $"has a default that is not allowed: it {unusable}";
        }
        else if (field.Type is InputType.WebAddress or InputType.TimeZone or InputType.EmailAddress && !InputValueConverter.TryConvert(field.Type, field.Default, out _, out var unreadable))
            yield return $"has a default that is not allowed: it {unreadable}";
        else if (limitsUsable && LimitProblem(field, field.Default) is { } problem)
            yield return $"has a default that is not allowed: it {problem}";
    }

    internal static int Compare(object left, object right) => ((IComparable)left).CompareTo(right);

    /// <summary>A value as text, written the way an operator types it.</summary>
    public static string Show(object value) =>
        value switch
        {
            bool yes => yes ? "true" : "false",
            InputList list => JsonSerializer.Serialize(list),
            TimeSpan duration => duration.ToString("c", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
            DateTimeOffset moment => moment.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
            IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
}
