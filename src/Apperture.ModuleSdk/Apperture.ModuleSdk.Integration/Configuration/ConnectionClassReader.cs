using System.Reflection;
using System.Text.RegularExpressions;

namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>Reads a class whose properties are connections. No instance is ever made. Every fault is collected, none is thrown.</summary>
internal static class ConnectionClassReader
{
    private static readonly Regex NamePattern = new("^[A-Za-z][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant);

    public static IReadOnlyList<ConnectionRequirement> Read(Type type, List<string> faults)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        foreach (var hidden in type.GetProperties(Any).Where(p => p.IsDefined(typeof(ConnectionAttribute)) && !IsPublicInstance(p)))
            faults.Add($"Connection '{NameOf(hidden)}' cannot be used, because its property is not a public instance property.");

        var nullability = new NullabilityInfoContext();
        var connections = new List<ConnectionRequirement>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.MetadataToken))
        {
            var name = NameOf(property);
            var attribute = property.GetCustomAttribute<ConnectionAttribute>();
            if (!NamePattern.IsMatch(name))
                faults.Add($"Connection '{name}' has a name that is not usable. Start with a letter and use only letters, digits, '.', '_' and '-'.");
            if (!seen.Add(name))
                faults.Add($"Connection '{name}' is declared more than once. Names that differ only in capital letters count as the same.");
            if (property.PropertyType.IsValueType || property.PropertyType == typeof(string) || property.PropertyType == typeof(object)
                || property.PropertyType.FullName is null)
            {
                faults.Add($"Connection '{name}' has the type {property.PropertyType.Name}, which is not a client. Use the type that a step resolves, such as IDbConnection.");
                continue;
            }

            connections.Add(new ConnectionRequirement
            {
                Name = name,
                Label = string.IsNullOrWhiteSpace(attribute?.Label) ? name : attribute.Label,
                Help = attribute?.Help ?? "",
                Required = nullability.Create(property).ReadState != NullabilityState.Nullable,
                ContractType = property.PropertyType.FullName,
                Kind = attribute?.Kind,
                Verification = attribute?.Verification ?? ConnectionVerificationExpectation.Required,
            });
        }

        return connections;
    }

    public static string NameOf(PropertyInfo property) => property.GetCustomAttribute<ConnectionAttribute>()?.Name ?? property.Name;

    private static bool IsPublicInstance(PropertyInfo property) => property.GetMethod is { IsPublic: true, IsStatic: false };
}
