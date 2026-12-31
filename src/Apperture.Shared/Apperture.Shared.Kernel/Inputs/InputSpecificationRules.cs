using System.Globalization;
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

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in spec.Fields)
        {
            var name = field.Name ?? "";
            if (name.StartsWith(ReservedPrefix, StringComparison.Ordinal))
                yield return Fault("uses a name that starts with '__', which is reserved for Apperture.");
            else if (!NamePattern.IsMatch(name))
                yield return Fault("has a name that is not usable. Start with a letter and use only letters, digits, '.', '_' and '-'.");
            if (!seen.Add(name))
                yield return Fault("is declared more than once. Names that differ only in capital letters count as the same.");

            if (!Enum.IsDefined(field.Type))
            {
                yield return Fault("has a type that Apperture does not know.");
                continue;
            }

            foreach (var message in FieldFaults(field))
                yield return Fault(message);

            InputProblem Fault(string message) => new(name, $"Input '{name}' {message}");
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

        if (field.Type is InputType.WebAddress or InputType.TimeZone)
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

        if (setting.Type != input.Type)
        {
            yield return $"takes its value from the setting '{setting.Name}', which has another type.";
            yield break;
        }

        // A saved setting must never be refused by the input it fills.
        if (WiderBelow(input.Min, setting.Min) || WiderAbove(input.Max, setting.Max)
            || (input.MinLength is { } min && (setting.MinLength ?? 0) < min)
            || (input.MaxLength is { } max && (setting.MaxLength ?? int.MaxValue) > max))
        {
            yield return $"takes its value from the setting '{setting.Name}', which allows values that the input refuses. Give both the same limits.";
        }

        if (input.Type == InputType.Choice && setting.Choices.FirstOrDefault(c => MatchChoice(input, c.Value) is null) is { } extra)
            yield return $"takes its value from the setting '{setting.Name}', whose choice '{extra.Value}' the input does not have.";

        if (setting.Default is not null && !Equals(setting.Default, input.Default))
            yield return $"takes its value from the setting '{setting.Name}', but their defaults differ. Give the input the same default or none.";

        static bool WiderBelow(object? input, object? setting) => input is not null && (setting is null || Compare(setting, input) < 0);
        static bool WiderAbove(object? input, object? setting) => input is not null && (setting is null || Compare(setting, input) > 0);
    }

    private static IEnumerable<string> FieldFaults(InputField field)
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

        if (field.Type == InputType.Choice)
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
        else if (field.Type is InputType.WebAddress or InputType.TimeZone && !InputValueConverter.TryConvert(field.Type, field.Default, out _, out var unreadable))
            yield return $"has a default that is not allowed: it {unreadable}";
        else if (limitsUsable && LimitProblem(field, field.Default) is { } problem)
            yield return $"has a default that is not allowed: it {problem}";
    }

    private static int Compare(object left, object right) => ((IComparable)left).CompareTo(right);

    /// <summary>A value as text, written the way an operator types it.</summary>
    public static string Show(object value) =>
        value switch
        {
            bool yes => yes ? "true" : "false",
            TimeSpan duration => duration.ToString("c", CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimeOnly time => time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture),
            DateTimeOffset moment => moment.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", CultureInfo.InvariantCulture),
            IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "",
        };
}
