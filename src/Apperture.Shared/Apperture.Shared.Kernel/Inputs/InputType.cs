namespace Apperture.Shared.Kernel.Inputs;

/// <summary>The kinds of value an operator can be asked for. The platform owns this list; new kinds are added at the end.</summary>
public enum InputType
{
    /// <summary>One line of text. Arrives as <see cref="string"/>.</summary>
    Text,

    /// <summary>Text of several lines. Arrives as <see cref="string"/>.</summary>
    LongText,

    /// <summary>A whole number. Arrives as <see cref="long"/>.</summary>
    WholeNumber,

    /// <summary>An exact decimal number. Arrives as <see cref="decimal"/>.</summary>
    Decimal,

    /// <summary>Yes or no. Arrives as <see cref="bool"/>.</summary>
    YesNo,

    /// <summary>A calendar date. Arrives as <see cref="DateOnly"/>.</summary>
    Date,

    /// <summary>A time of day. Arrives as <see cref="TimeOnly"/>.</summary>
    Time,

    /// <summary>A date and time with its offset from UTC. Arrives as <see cref="DateTimeOffset"/>.</summary>
    DateTime,

    /// <summary>A length of time. Arrives as <see cref="TimeSpan"/>.</summary>
    Duration,

    /// <summary>One value from a declared list. Arrives as <see cref="string"/>.</summary>
    Choice,

    /// <summary>A full http or https address. Arrives as <see cref="string"/>, and in a class as <see cref="Uri"/>.</summary>
    WebAddress,

    /// <summary>The name of a time zone. Arrives as <see cref="string"/>, and in a class as <see cref="TimeZoneInfo"/>.</summary>
    TimeZone,

    /// <summary>A password, key or token. Only a setting can be one. Its value is stored apart and is read through <see cref="SecretInput"/>.</summary>
    Secret,
}

/// <summary>Facts about each <see cref="InputType"/>.</summary>
public static class InputTypes
{
    private static readonly IReadOnlyDictionary<InputType, string> Tokens = new Dictionary<InputType, string>
    {
        [InputType.Text] = "text",
        [InputType.LongText] = "longText",
        [InputType.WholeNumber] = "wholeNumber",
        [InputType.Decimal] = "decimal",
        [InputType.YesNo] = "yesNo",
        [InputType.Date] = "date",
        [InputType.Time] = "time",
        [InputType.DateTime] = "dateTime",
        [InputType.Duration] = "duration",
        [InputType.Choice] = "choice",
        [InputType.WebAddress] = "webAddress",
        [InputType.TimeZone] = "timeZone",
        [InputType.Secret] = "secret",
    };

    /// <summary>The name of the type in a saved specification.</summary>
    public static string Token(this InputType type) =>
        Tokens.TryGetValue(type, out var token) ? token : throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown input type.");

    /// <summary>Finds a type by its saved name.</summary>
    public static bool TryFromToken(string? token, out InputType type)
    {
        foreach (var pair in Tokens)
        {
            if (string.Equals(pair.Value, token, StringComparison.Ordinal))
            {
                type = pair.Key;
                return true;
            }
        }

        type = default;
        return false;
    }

    /// <summary>How a value typed as text must be written, or null when any text will do.</summary>
    public static string? ExpectedFormat(this InputType type) =>
        type switch
        {
            InputType.Date => "yyyy-MM-dd, such as 2026-01-31",
            InputType.Time => "HH:mm or HH:mm:ss, such as 14:30",
            InputType.DateTime => "date, time and offset, such as 2026-01-31T14:30:00+00:00",
            InputType.Duration => "[days.]hh:mm:ss, such as 01:30:00",
            InputType.WebAddress => "a full address, such as https://example.com/api",
            InputType.TimeZone => "a time zone name, such as Europe/London",
            _ => null,
        };

    internal static Type ValueType(this InputType type) =>
        type switch
        {
            InputType.Text or InputType.LongText or InputType.Choice => typeof(string),
            InputType.WebAddress or InputType.TimeZone or InputType.Secret => typeof(string),
            InputType.WholeNumber => typeof(long),
            InputType.Decimal => typeof(decimal),
            InputType.YesNo => typeof(bool),
            InputType.Date => typeof(DateOnly),
            InputType.Time => typeof(TimeOnly),
            InputType.DateTime => typeof(DateTimeOffset),
            InputType.Duration => typeof(TimeSpan),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown input type."),
        };

    internal static bool IsText(this InputType type) => type is InputType.Text or InputType.LongText;

    internal static bool HasRange(this InputType type) => !type.IsText() && type is not (InputType.YesNo or InputType.Choice or InputType.WebAddress or InputType.TimeZone or InputType.Secret);
}
