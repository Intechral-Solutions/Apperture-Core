using System.Globalization;
using System.Text.Json;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>How a step gets its inputs, and how saved requests become values.</summary>
public static class InputReading
{
    /// <summary>
    /// The inputs as the class that describes them. An input that was not given keeps the property's starting value. Names the
    /// class does not have are left alone, so a step can read only the part it needs.
    /// </summary>
    /// <exception cref="InputReadException">A value does not have the type of its property. The message names every such input.</exception>
    public static T ReadInputs<T>(this IReadOnlyDictionary<string, object?> parameters)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var plan = InputSpecification.PlanFor(typeof(T));
        plan.Specification.ThrowIfFaulty();

        var inputs = Activator.CreateInstance<T>();
        var problems = new List<InputProblem>();
        foreach (var (field, property) in plan.Bindings)
        {
            if (!parameters.TryGetValue(field.Name, out var raw))
                continue;
            if (field.Type == InputType.Secret && raw is SecretInput secret)
            {
                property.SetValue(inputs, secret);
                continue;
            }

            if (!InputValueConverter.TryConvert(field.Type, raw, out var value, out var problem))
            {
                problems.Add(new InputProblem(field.Name, $"{field.DisplayName} {problem}"));
                continue;
            }

            if (value is null)
                continue;

            var target = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (target.IsEnum)
            {
                if (InputSpecificationRules.MatchChoice(field, (string)value) is not { } choice)
                {
                    problems.Add(new InputProblem(field.Name, $"{field.DisplayName} {InputSpecificationRules.LimitProblem(field, value)}"));
                    continue;
                }

                value = Enum.Parse(target, choice);
            }
            else if (target == typeof(Uri))
            {
                value = new Uri((string)value, UriKind.Absolute);
            }
            else if (target == typeof(TimeZoneInfo))
            {
                value = TimeZoneInfo.FindSystemTimeZoneById((string)value);
            }
            else if (value is long whole && target != typeof(long))
            {
                try
                {
                    value = Convert.ChangeType(whole, target, CultureInfo.InvariantCulture);
                }
                catch (OverflowException)
                {
                    problems.Add(new InputProblem(field.Name, $"{field.DisplayName} is larger or smaller than this step can hold."));
                    continue;
                }
            }

            property.SetValue(inputs, value);
        }

        return problems.Count == 0 ? inputs : throw new InputReadException(problems);
    }

    /// <summary>
    /// The saved values of a request for a run that is about to start: typed by the description when there is one, and otherwise
    /// with their natural JSON types. Null when the request holds no values and the description adds none.
    /// </summary>
    /// <exception cref="InputReadException">A declared value cannot be read. The message names every such input.</exception>
    public static IReadOnlyDictionary<string, object?>? ReadAcceptedRequest(string? parametersJson, InputSpecification? specification)
    {
        var saved = ReadSaved(parametersJson);
        if (specification is null)
            return saved?.ToDictionary(p => p.Key, p => InputValueConverter.Natural((JsonElement)p.Value!), StringComparer.Ordinal);

        var result = specification.Check(saved, InputCheckOptions.AcceptedRun);
        if (!result.IsValid)
            throw new InputReadException(result.Problems);
        return result.Values.Count == 0 ? null : result.Values;
    }

    /// <summary>The saved values of a request exactly as they were stored, each as a <see cref="JsonElement"/>. Null when there are none.</summary>
    public static IReadOnlyDictionary<string, object?>? ReadSaved(string? parametersJson)
    {
        if (string.IsNullOrWhiteSpace(parametersJson))
            return null;
        var saved = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(parametersJson);
        return saved is { Count: > 0 }
            ? saved.ToDictionary(p => p.Key, p => (object?)p.Value, StringComparer.Ordinal)
            : null;
    }

    /// <summary><see cref="ReadSaved"/> for values that someone may have damaged in the database. False when they are not a set of named values.</summary>
    public static bool TryReadSaved(string? parametersJson, out IReadOnlyDictionary<string, object?>? saved)
    {
        try
        {
            saved = ReadSaved(parametersJson);
            return true;
        }
        catch (JsonException)
        {
            saved = null;
            return false;
        }
    }
}
