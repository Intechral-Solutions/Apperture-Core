using System.Text;
using System.Text.Json;

namespace Apperture.Core.Application.Execution;

/// <summary>The form in which a step's data is saved for the steps after it. For hosts that run steps, not for steps.</summary>
public static class StepData
{
    /// <summary>The most that one step can save, in bytes of UTF-8 JSON.</summary>
    public const int MaxBytes = 64 * 1024;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <exception cref="InvalidOperationException">The data is larger than <see cref="MaxBytes"/>.</exception>
    public static string ToJson<T>(T data)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(data);
        var json = JsonSerializer.Serialize(data, Options);
        var size = Encoding.UTF8.GetByteCount(json);
        return size <= MaxBytes
            ? json
            : throw new InvalidOperationException(
                $"A step can save {MaxBytes / 1024} KB for later steps, and this is {(size + 1023) / 1024} KB. Save where the data is, such as a file or a table, instead of the data itself.");
    }

    /// <exception cref="StepDataMissingException"><paramref name="json"/> is null: the step saved nothing.</exception>
    public static T FromJson<T>(string stepName, string? json)
        where T : class =>
        json is null
            ? throw new StepDataMissingException(stepName)
            : JsonSerializer.Deserialize<T>(json, Options) ?? throw new StepDataMissingException(stepName);
}

/// <summary>A step needs what an earlier step saved, and there is nothing.</summary>
public sealed class StepDataMissingException(string stepName)
    : InvalidOperationException(
        $"Nothing saved by step '{stepName}' was found. The step did not save it, or it was interrupted and an operator confirmed that its work was done.")
{
    public string StepName { get; } = stepName;
}
