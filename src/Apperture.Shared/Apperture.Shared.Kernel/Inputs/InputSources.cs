using System.Text.Json;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>A setting that is saved for an integration. A problem means that the saved value cannot be used.</summary>
public sealed record SavedSetting(object? Value, string? Problem = null);

/// <summary>Where a value of a run came from. Saved with the run, so the words must not change.</summary>
public static class InputSources
{
    /// <summary>A person or an API caller gave it when the run was started.</summary>
    public const string Entered = "entered";

    /// <summary>It is saved with the schedule that started the run.</summary>
    public const string Schedule = "schedule";

    /// <summary>It was the integration's saved setting when the run was started.</summary>
    public const string Setting = "setting";

    /// <summary>Nothing was given or saved, so the module's default was used.</summary>
    public const string Default = "default";

    /// <summary>Apperture set it, for example to retry one failed item.</summary>
    public const string Apperture = "apperture";

    /// <summary>Null when no source is known.</summary>
    public static string? ToJson(IReadOnlyDictionary<string, string>? sources) =>
        sources is { Count: > 0 } ? JsonSerializer.Serialize(sources) : null;

    /// <summary>The saved sources of a run. Empty for a run from before sources were saved.</summary>
    public static IReadOnlyDictionary<string, string> FromJson(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? new Dictionary<string, string>()
            : JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];

    /// <summary>
    /// The sources of a run that repeats an earlier one. A repeated value keeps the source it had, and a value whose source was
    /// never saved stays without one, because calling it entered would be a guess.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Repeat(InputCheckResult repeated, IReadOnlyDictionary<string, string> original)
    {
        ArgumentNullException.ThrowIfNull(repeated);
        ArgumentNullException.ThrowIfNull(original);
        var sources = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, source) in repeated.Sources)
        {
            if (original.TryGetValue(name, out var before))
                sources[name] = before;
            else if (source != Entered)
                sources[name] = source;
        }

        return sources;
    }
}
