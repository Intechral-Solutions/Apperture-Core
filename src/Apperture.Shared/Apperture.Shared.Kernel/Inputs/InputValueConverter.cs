using System.Globalization;
using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>
/// Turns one value into the .NET type of its input. Forms and saved requests hold some numbers and yes-or-no values as text, so
/// text that is exactly such a value is accepted. Nothing is rounded, cut or guessed.
/// </summary>
internal static class InputValueConverter
{
    private static readonly string[] TimeFormats = ["HH:mm", "HH:mm:ss", "HH:mm:ss.FFFFFFF"];

    // The offset is required: without it the same text means a different moment on another machine.
    private static readonly Regex MomentPattern =
        new(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant);

    /// <summary>
    /// False with a problem when the value cannot be read. True with a null value when nothing was given, which includes blank
    /// text for every type except text itself.
    /// </summary>
    /// <remarks>For one simple value. <see cref="InputStructures"/> reads the types that hold several.</remarks>
    public static bool TryConvert(InputType type, object? raw, out object? value, out string? problem)
    {
        value = null;
        problem = null;
        if (raw is JsonElement json)
        {
            raw = json.ValueKind switch
            {
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                JsonValueKind.String => json.GetString(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => new JsonNumber(json.GetRawText()),
                _ => json,
            };
        }

        if (raw is null)
            return true;

        if (type.IsText())
            return raw is string ? Accept(raw, out value) : Refuse("must be text.", out problem);

        var text = (raw as string)?.Trim();
        if (text is { Length: 0 })
            return true;

        switch (type)
        {
            case InputType.Choice:
                return text is not null ? Accept(text, out value) : Refuse("must be one of its choices.", out problem);

            case InputType.WebAddress:
                return TryWebAddress(text, out value, out problem);

            case InputType.EmailAddress:
                return IsEmailAddress(text) ? Accept(text, out value) : Refuse($"must be {type.ExpectedFormat()}.", out problem);

            case InputType.TimeZone:
                return text is not null && TimeZoneInfo.TryFindSystemTimeZoneById(text, out _)
                    ? Accept(text, out value)
                    : Refuse("must be a time zone name, such as Europe/London.", out problem);

            case InputType.Secret:
                // The text itself is never repeated in the message.
                return Refuse("is a secret. It is set on its own and is never given with other values.", out problem);

            case InputType.WholeNumber:
                return TryWholeNumber(raw, text, out value, out problem);

            case InputType.Decimal:
            case InputType.Money:
                return TryDecimal(raw, text, out value, out problem);

            case InputType.YesNo:
                if (raw is bool || (text is not null && bool.TryParse(text, out var parsed) && Accept(parsed, out raw)))
                    return Accept(raw, out value);
                return Refuse("must be true or false.", out problem);

            case InputType.Date:
                if (raw is DateOnly || (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) && Accept(date, out raw)))
                    return Accept(raw, out value);
                break;

            case InputType.Time:
                if (raw is TimeOnly || (TimeOnly.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) && Accept(time, out raw)))
                    return Accept(raw, out value);
                break;

            case InputType.DateTime:
                if (raw is DateTimeOffset
                    || (text is not null && MomentPattern.IsMatch(text)
                        && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment) && Accept(moment, out raw)))
                {
                    return Accept(raw, out value);
                }

                break;

            case InputType.Duration:
                // A bare number would be read as days, which nobody writing "30" is likely to mean.
                if (raw is TimeSpan
                    || (text is not null && text.Contains(':') && TimeSpan.TryParseExact(text, "c", CultureInfo.InvariantCulture, out var duration) && Accept(duration, out raw)))
                {
                    return Accept(raw, out value);
                }

                break;
        }

        return Refuse($"must be written as {type.ExpectedFormat()}.", out problem);
    }

    /// <summary>
    /// The plain .NET value of saved JSON when no description says what it should be: text, <see cref="long"/>,
    /// <see cref="decimal"/>, <see cref="bool"/> or null. A number neither type can hold exactly, a list and an object stay as JSON.
    /// </summary>
    public static object? Natural(JsonElement json) =>
        json.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.String => json.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when json.TryGetInt64(out var whole) => whole,
            JsonValueKind.Number when TryExactDecimal(json.GetRawText(), out var number) => number,
            _ => json.Clone(),
        };

    private static bool TryWebAddress(string? text, out object? value, out string? problem)
    {
        value = null;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var address) || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            return Refuse("must be a full web address, such as https://example.com/api.", out problem);
        if (address.UserInfo.Length > 0)
            return Refuse("must not contain a user name or password.", out problem);
        problem = null;
        return Accept(text, out value);
    }

    /// <summary>One plain address. The .NET reader also takes names, comments and quotes, which not every mail system does.</summary>
    private static bool IsEmailAddress(string? text) =>
        text is { Length: <= 254 }
        && !text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or ',' or ';' or '<' or '>' or '(' or ')')
        && MailAddress.TryCreate(text, out var address)
        && string.Equals(address.Address, text, StringComparison.Ordinal);

    private static bool TryWholeNumber(object raw, string? text, out object? value, out string? problem)
    {
        value = null;
        problem = null;
        switch (raw)
        {
            case long or int or short or byte:
                return Accept(Convert.ToInt64(raw, CultureInfo.InvariantCulture), out value);
            case decimal or double or float or JsonNumber or string:
                break;
            default:
                return Refuse("must be a whole number.", out problem);
        }

        var source = text ?? NumberText(raw);
        if (long.TryParse(source, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole))
            return Accept(whole, out value);
        if (!TryExactDecimal(source, out var number))
        {
            return source.TrimStart('-', '+').All(char.IsAsciiDigit)
                ? Refuse("is larger or smaller than a whole number can be.", out problem)
                : Refuse("must be a whole number.", out problem);
        }

        if (number != decimal.Truncate(number))
            return Refuse("must be a whole number.", out problem);
        return number is >= long.MinValue and <= long.MaxValue
            ? Accept((long)number, out value)
            : Refuse("is larger or smaller than a whole number can be.", out problem);
    }

    private static bool TryDecimal(object raw, string? text, out object? value, out string? problem)
    {
        value = null;
        problem = null;
        switch (raw)
        {
            case decimal:
                return Accept(raw, out value);
            case long or int or short or byte:
                return Accept(Convert.ToDecimal(raw, CultureInfo.InvariantCulture), out value);
            case double or float or JsonNumber or string:
                break;
            default:
                return Refuse("must be a number.", out problem);
        }

        var source = text ?? NumberText(raw);
        if (TryExactDecimal(source, out var number))
            return Accept(number, out value);
        return decimal.TryParse(source, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            ? Refuse("has more digits than can be kept exactly.", out problem)
            : Refuse("must be a number.", out problem);
    }

    private static string NumberText(object raw) =>
        raw switch
        {
            JsonNumber number => number.Text,
            double number => number.ToString("R", CultureInfo.InvariantCulture),
            float number => number.ToString("R", CultureInfo.InvariantCulture),
            decimal number => number.ToString(CultureInfo.InvariantCulture),
            _ => raw.ToString() ?? "",
        };

    /// <summary>.NET rounds a decimal with too many digits without saying so. This refuses it instead.</summary>
    private static bool TryExactDecimal(string text, out decimal number)
    {
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            return false;
        return Digits(text) == Digits(number.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>The significant digits and where the decimal point falls, so that 1.50, 1.5 and 15e-1 compare as equal.</summary>
    private static (string Digits, long Scale) Digits(string text)
    {
        var span = text.TrimStart('-', '+');
        long exponent = 0;
        var e = span.IndexOfAny(['e', 'E']);
        if (e >= 0)
        {
            exponent = long.TryParse(span[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed) ? parsed : long.MinValue / 2;
            span = span[..e];
        }

        var point = span.IndexOf('.');
        var scale = point < 0 ? 0 : span.Length - point - 1;
        var digits = span.Replace(".", "").TrimStart('0');
        var trimmed = digits.TrimEnd('0');
        return trimmed.Length == 0 ? ("", 0) : (trimmed, exponent - scale + (digits.Length - trimmed.Length));
    }

    private static bool Accept(object? accepted, out object? value)
    {
        value = accepted;
        return true;
    }

    private static bool Refuse(string reason, out string? problem)
    {
        problem = reason;
        return false;
    }

    private sealed record JsonNumber(string Text);
}
