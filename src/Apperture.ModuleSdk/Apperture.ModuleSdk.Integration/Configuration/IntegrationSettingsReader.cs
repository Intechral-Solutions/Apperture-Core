using Apperture.Shared.Kernel.Inputs;

namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>Stands for a saved value that cannot be used, so that a step fails with the reason and never gets the default instead.</summary>
public sealed record UnusableSetting(string Problem);

/// <summary>Turns saved settings into the class a step asked for. The worker and the test host both use it.</summary>
public static class IntegrationSettingsReader
{
    /// <param name="declared">The settings of the module, whose rules and defaults apply.</param>
    /// <param name="saved">Saved values by setting name. A secret is a <see cref="SecretInput"/> and a value that cannot be used an <see cref="UnusableSetting"/>; leave out what is not saved.</param>
    /// <exception cref="IntegrationConfigurationException">A saved value breaks its rules, or a required setting is missing.</exception>
    public static T Read<T>(InputSpecification declared, IReadOnlyDictionary<string, object?> saved)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(saved);

        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        var problems = new List<(string Code, InputProblem Problem)>();
        foreach (var asked in InputSpecification.For<T>().Fields)
        {
            if (declared.Find(asked.Name) is not { } field)
            {
                throw new InvalidOperationException(
                    $"The class '{typeof(T).Name}' reads the setting '{asked.Name}', which the module does not declare. Add it to the module's settings class.");
            }

            // Left alone, the class would supply a value of its own, such as 0, that no operator can see.
            if (!field.Required && field.Default is null && (asked.Required || asked.Default is not null))
            {
                throw new InvalidOperationException(
                    $"The class '{typeof(T).Name}' cannot tell when the setting '{field.Name}' is not set, because the module declares it as optional and without a default. Make its property nullable, or give the setting a default in the module's settings class.");
            }

            saved.TryGetValue(field.Name, out var raw);
            if (raw is UnusableSetting unusable)
            {
                problems.Add(("invalid_setting", new InputProblem(field.Name, unusable.Problem)));
                continue;
            }

            if (field.Type == InputType.Secret && raw is SecretInput)
            {
                values[field.Name] = raw;
                continue;
            }

            if (!field.TryRead(raw, out var value, out var problem))
            {
                problems.Add(("invalid_setting", problem!));
                continue;
            }

            value ??= field.Default;
            if (value is not null)
                values[field.Name] = value;
            else if (field.Required)
                problems.Add((field.Type == InputType.Secret ? "missing_secret" : "missing_setting", new InputProblem(field.Name, $"{field.DisplayName} is not set.")));
        }

        if (problems.Count > 0)
        {
            throw new IntegrationConfigurationException(
                problems[0].Code,
                "The integration's settings cannot be used. " + string.Join(" ", problems.Select(p => p.Problem.Message)),
                settingKey: problems[0].Problem.Field);
        }

        try
        {
            return values.ReadInputs<T>();
        }
        catch (InputReadException ex)
        {
            // The class asks for another type than the module declares.
            throw new IntegrationConfigurationException(
                "invalid_setting",
                $"The integration's settings do not fit the class '{typeof(T).Name}'. " + string.Join(" ", ex.Problems.Select(p => p.Message)),
                settingKey: ex.Problems[0].Field);
        }
    }
}
