using System.Globalization;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Management.Ui.Forms;

/// <summary>How inputs, their limits and their values read on a form.</summary>
public static class InputWording
{
    /// <summary>What the field accepts, in one short sentence. Null when anything of its type will do.</summary>
    public static string? Limits(InputField field)
    {
        var parts = new List<string>();
        if (field.Type is InputType.Duration or InputType.WebAddress or InputType.TimeZone)
            parts.Add($"Write {field.Type.ExpectedFormat()}.");

        var min = field.Min is null ? null : InputField.ToText(field.Min);
        var max = field.Max is null ? null : InputField.ToText(field.Max);
        if (min is not null && max is not null)
            parts.Add($"From {min} to {max}.");
        else if (min is not null)
            parts.Add($"{min} or more.");
        else if (max is not null)
            parts.Add($"{max} or less.");

        if (field.MinLength is > 0 && field.MaxLength is not null)
            parts.Add($"{field.MinLength} to {field.MaxLength} characters.");
        else if (field.MinLength is > 0)
            parts.Add($"At least {field.MinLength} characters.");
        else if (field.MaxLength is not null)
            parts.Add($"Up to {field.MaxLength} characters.");
        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    /// <summary>A value as the operator knows it: the label of a choice, Yes or No, and a moment in the operator's time zone.</summary>
    public static string Show(InputField field, string text, TimeZoneInfo zone) =>
        field.Type switch
        {
            InputType.YesNo when bool.TryParse(text, out var yes) => yes ? "Yes" : "No",
            InputType.Choice => field.Choices.FirstOrDefault(c => string.Equals(c.Value, text, StringComparison.OrdinalIgnoreCase))?.Label ?? text,
            InputType.DateTime when ToLocal(text, zone) is { } local => $"{local.Replace('T', ' ')} ({zone.Id})",
            _ => text,
        };

    /// <summary>A moment as the date and time on a clock in <paramref name="zone"/>, for the browser's date and time picker.</summary>
    public static string? ToLocal(string? text, TimeZoneInfo zone) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var moment)
            ? TimeZoneInfo.ConvertTime(moment, zone).ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture)
            : null;

    /// <summary>
    /// The moment at which a clock in <paramref name="zone"/> shows this date and time. When the clock shows it twice, the later
    /// one is meant. A time the clock skips is moved forward, and the field then shows the time that is used.
    /// </summary>
    public static string? FromLocal(string? local, TimeZoneInfo zone)
    {
        if (!DateTime.TryParse(local, CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
            return null;
        clock = DateTime.SpecifyKind(clock, DateTimeKind.Unspecified);
        var offset = zone.IsAmbiguousTime(clock) ? zone.GetAmbiguousTimeOffsets(clock).Min() : zone.GetUtcOffset(clock);
        var moment = TimeZoneInfo.ConvertTime(new DateTimeOffset(clock, offset), zone);
        return InputField.ToText(moment);
    }
}
