using System.Text.Json;

namespace Apperture.Shared.Kernel.Inputs;

/// <summary>
/// Reads an input file. The class of a module owns the names, types and limits of its inputs. The file adds groups and wording,
/// and may make a rule stricter. It can never loosen a rule or change a type, so a step always gets what its class promises.
/// </summary>
internal static class InputFile
{
    private static readonly HashSet<string> OwnedByClass =
        new(["name", "type", "default", "platformSupplied", "fromSetting", "currency", "decimals", "itemType"], StringComparer.Ordinal);

    /// <summary>The inputs in the order they came, changed as the file says, and its groups. What is wrong goes to <paramref name="faults"/>.</summary>
    /// <remarks>This includes what the general rules find in the result, so that such a fault can name the file as well.</remarks>
    public static (IReadOnlyList<InputField> Fields, IReadOnlyList<InputGroup> Groups) Apply(
        string id,
        int version,
        IReadOnlyList<InputField> fields,
        string json,
        string fileName,
        List<InputProblem> faults)
    {
        void Fault(string message) => faults.Add(new InputProblem("", $"The input file '{fileName}' {message}"));

        var changed = fields.ToList();
        var groups = new List<InputGroup>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                Fault("must be a JSON object.");
                return Checked([]);
            }

            if (!document.RootElement.TryGetProperty("id", out _))
                Fault("has no id.");
            foreach (var property in document.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "$schema" when property.Value.ValueKind == JsonValueKind.String:
                        break;
                    case "id":
                        if (InputSpecificationJson.Text(property.Value) != id)
                            Fault($"is for the inputs '{property.Value}', not for '{id}'.");
                        break;
                    case "groups":
                        if (!InputSpecificationJson.TryReadGroups(property.Value, groups))
                            Fault("has a group that cannot be read. A group has a title, a list of fields and, if you like, a help text.");
                        break;
                    case "fields" when property.Value.ValueKind == JsonValueKind.Object:
                        ApplyEach(changed, property.Value, "fields", Fault);
                        break;
                    default:
                        Fault($"has an unknown or unreadable property '{property.Name}'.");
                        break;
                }
            }
        }
        catch (JsonException ex)
        {
            Fault("is not valid JSON. " + ex.Message);
        }

        // Said here, so that the message names the file.
        foreach (var name in groups.SelectMany(g => g.Fields).Where(n => fields.All(f => f.Name != n)).Distinct(StringComparer.Ordinal))
            Fault($"names the input '{name}' in a group. Its class has no such input.");
        foreach (var field in fields.Where(f => f.PlatformSupplied && groups.Any(g => g.Fields.Contains(f.Name))))
            Fault($"puts '{field.Name}' in a group, but Apperture supplies that value and no form shows it.");
        return Checked(groups.Select(g => g with { Fields = g.Fields.Where(n => fields.Any(f => f.Name == n)).ToList() }).Where((g, i) => g.Fields.Count > 0 || groups[i].Fields.Count == 0).ToList());

        (IReadOnlyList<InputField>, IReadOnlyList<InputGroup>) Checked(IReadOnlyList<InputGroup> kept)
        {
            // With the new labels, because a message may name an input by its label.
            var before = new InputSpecification(id, version, fields.Select((f, i) => WithLabelsOf(f, changed[i]))).Faults;
            faults.AddRange(new InputSpecification(id, version, changed, kept).Faults
                .Select(f => before.Contains(f) ? f : f with { Message = $"The input file '{fileName}' has a fault. {f.Message}" }));
            return (changed, kept);
        }
    }

    private static InputField WithLabelsOf(InputField field, InputField other) =>
        field with { Label = other.Label, Columns = field.Columns.Select((c, i) => WithLabelsOf(c, other.Columns[i])).ToList() };

    /// <summary>One input as its file describes it. The faults of the file are reported where the whole specification is used.</summary>
    public static InputField ApplyToOne(InputField field, string json, string fileName)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.TryGetProperty("fields", out var all) && all.ValueKind == JsonValueKind.Object
                && all.TryGetProperty(field.Name, out var own) && own.ValueKind == JsonValueKind.Object)
                return Tighten(field, own, field.Name, _ => { });
        }
        catch (JsonException)
        {
            // Reported as a fault of the file named by fileName.
        }

        return field;
    }

    private static void ApplyEach(List<InputField> fields, JsonElement json, string where, Action<string> fault)
    {
        foreach (var entry in json.EnumerateObject())
        {
            var path = $"{where}.{entry.Name}";
            var at = fields.FindIndex(f => f.Name == entry.Name);
            if (at < 0)
                fault($"describes '{path}'. Its class has no such input.");
            else if (fields[at].PlatformSupplied)
                fault($"describes '{path}', but Apperture supplies that value and no form shows it.");
            else if (entry.Value.ValueKind != JsonValueKind.Object)
                fault($"must describe '{path}' with a JSON object.");
            else
                fields[at] = Tighten(fields[at], entry.Value, path, fault);
        }
    }

    private static InputField Tighten(InputField field, JsonElement json, string path, Action<string> fault)
    {
        foreach (var property in json.EnumerateObject())
        {
            var value = property.Value;
            var where = $"{path}.{property.Name}";
            switch (property.Name)
            {
                case "label" when InputSpecificationJson.Text(value) is { } label && !string.IsNullOrWhiteSpace(label):
                    field = field with { Label = label };
                    break;
                case "help" when InputSpecificationJson.Text(value) is { } help && !string.IsNullOrWhiteSpace(help):
                    field = field with { Help = help };
                    break;
                case "required" when value.ValueKind == JsonValueKind.True:
                    field = field with { Required = true };
                    break;
                case "required" when value.ValueKind == JsonValueKind.False:
                    fault(field.Required ? $"makes '{path}' optional, which would loosen the rule of its class." : $"has '{where}' set to false. Leave it out.");
                    break;
                case "min" when Limit(field, value) is { } min:
                    if (field.Min is not null && InputSpecificationRules.Compare(min, field.Min) < 0)
                        Loosens(field.Min);
                    else
                        field = field with { Min = min };
                    break;
                case "max" when Limit(field, value) is { } max:
                    if (field.Max is not null && InputSpecificationRules.Compare(max, field.Max) > 0)
                        Loosens(field.Max);
                    else
                        field = field with { Max = max };
                    break;
                case "minLength" when InputSpecificationJson.Whole(value, out var shortest):
                    if (shortest < field.MinLength)
                        Loosens(field.MinLength);
                    else
                        field = field with { MinLength = shortest };
                    break;
                case "maxLength" when InputSpecificationJson.Whole(value, out var longest):
                    if (longest > field.MaxLength)
                        Loosens(field.MaxLength);
                    else
                        field = field with { MaxLength = longest };
                    break;
                case "minItems" when InputSpecificationJson.Whole(value, out var fewest):
                    if (fewest < field.MinItems)
                        Loosens(field.MinItems);
                    else
                        field = field with { MinItems = fewest };
                    break;
                case "maxItems" when InputSpecificationJson.Whole(value, out var most):
                    if (most > field.MaxItems)
                        Loosens(field.MaxItems);
                    else
                        field = field with { MaxItems = most };
                    break;
                case "choices":
                    var choices = new List<InputChoice>();
                    if (!InputSpecificationJson.Choices(value, choices) || choices.Count == 0)
                        fault($"has a list '{where}' that cannot be read. Each choice has a value and, if you like, a label.");
                    else if (choices.FirstOrDefault(c => field.Choices.All(d => d.Value != c.Value)) is { } added)
                        fault($"adds the choice '{added.Value}' to '{path}'. Its class does not have it.");
                    else
                        field = field with { Choices = choices };
                    break;
                case "columns" when value.ValueKind == JsonValueKind.Object && field.Type == InputType.Rows:
                    var columns = field.Columns.ToList();
                    ApplyEach(columns, value, where, fault);
                    field = field with { Columns = columns };
                    break;
                case var owned when OwnedByClass.Contains(owned):
                    fault($"sets '{where}', which only the class can.");
                    break;
                default:
                    fault($"has an unknown or unreadable property '{where}'.");
                    break;
            }

            void Loosens(object? limit) => fault($"sets '{where}' to {value}, which would loosen the limit {InputSpecificationRules.Show(limit!)} of its class.");
        }

        return field;
    }

    private static object? Limit(InputField field, JsonElement json)
    {
        var type = field.Type == InputType.List ? field.ItemType ?? InputType.Text : field.Type;
        return type.HasRange() && InputValueConverter.TryConvert(type, json, out var value, out _) ? value : null;
    }
}
