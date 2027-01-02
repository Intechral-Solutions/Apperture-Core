using System.Collections;
using System.Globalization;
using System.Net.Mail;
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

        var problems = new List<InputProblem>();
        var inputs = (T)Fill(plan, typeof(T), parameters, problems);
        return problems.Count == 0 ? inputs : throw new InputReadException(problems);
    }

    /// <summary>An instance of the class of a plan, with a value for every property whose input is named.</summary>
    private static object Fill(InputClassPlan plan, Type type, IReadOnlyDictionary<string, object?> parameters, List<InputProblem> problems)
    {
        var inputs = Activator.CreateInstance(type)!;
        foreach (var (field, property) in plan.Bindings)
        {
            if (!parameters.TryGetValue(field.Name, out var raw))
                continue;
            if (field.Type == InputType.Secret && raw is SecretInput secret)
            {
                property.SetValue(inputs, secret);
                continue;
            }

            object? value;
            string? problem;
            if (field.Type.IsStructured())
                field.TryReadValue(raw, InputCheckOptions.AcceptedRun, out value, out problem);
            else
                InputValueConverter.TryConvert(field.Type, raw, out value, out problem);
            if (problem is not null)
            {
                problems.Add(new InputProblem(field.Name, $"{field.DisplayName} {problem}"));
                continue;
            }

            if (value is null)
                continue;

            var target = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (value is InputList list)
                property.SetValue(inputs, ToCollection(field, target, list, problems));
            else if (TryFit(target, ref value, out var reason))
                property.SetValue(inputs, value);
            else
                problems.Add(new InputProblem(field.Name, $"{field.DisplayName} {reason}"));
        }

        return inputs;
    }

    /// <summary>The values as the collection that a property asks for. What does not fit is added to the problems and left out.</summary>
    private static object ToCollection(InputField field, Type target, InputList list, List<InputProblem> problems)
    {
        var element = InputCollectionTypes.ElementOf(target)!;
        var fitted = new ArrayList();
        for (var i = 0; i < list.Count; i++)
        {
            object item = list[i];
            if (item is InputRow row)
            {
                var rowProblems = new List<InputProblem>();
                fitted.Add(Fill(InputSpecification.RowPlanFor(element), element, row, rowProblems));
                problems.AddRange(rowProblems.Select(p => new InputProblem(field.Name, $"{field.DisplayName} row {i + 1}: {p.Message}")));
            }
            else if (TryFit(element, ref item, out var reason))
                fitted.Add(item);
            else
                problems.Add(new InputProblem(field.Name, $"{field.DisplayName} value {i + 1} {reason}"));
        }

        var array = fitted.ToArray(element);
        return target.IsAssignableFrom(array.GetType()) ? array : Activator.CreateInstance(target, array)!;
    }

    /// <summary>One simple value as the type of its property. False with a reason when that type cannot hold it.</summary>
    private static bool TryFit(Type target, ref object value, out string? reason)
    {
        reason = null;
        var given = value;
        if (target.IsEnum)
        {
            // Compared with the enum itself: an input file may offer fewer choices than a run that was accepted before it.
            var names = Enum.GetNames(target);
            if (names.FirstOrDefault(n => string.Equals(n, ((string)given).Trim(), StringComparison.OrdinalIgnoreCase)) is not { } choice)
            {
                reason = $"must be one of: {string.Join(", ", names)}.";
                return false;
            }

            value = Enum.Parse(target, choice);
        }
        else if (target == typeof(Uri))
        {
            value = new Uri((string)value, UriKind.Absolute);
        }
        else if (target == typeof(MailAddress))
        {
            value = new MailAddress((string)value);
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
                reason = "is larger or smaller than this step can hold.";
                return false;
            }
        }

        return true;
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
