namespace Apperture.Shared.Kernel.Inputs;

/// <summary>Which .NET collections an input class may use for several values.</summary>
internal static class InputCollectionTypes
{
    private static readonly HashSet<Type> Supported =
    [
        typeof(IReadOnlyList<>), typeof(IReadOnlyCollection<>), typeof(IEnumerable<>), typeof(IList<>), typeof(ICollection<>), typeof(List<>),
    ];

    /// <summary>The type of each value of an array or list. Null when the type is not one of those.</summary>
    public static Type? ElementOf(Type type)
    {
        if (type.IsSZArray)
            return type.GetElementType();
        return type.IsGenericType && Supported.Contains(type.GetGenericTypeDefinition()) ? type.GetGenericArguments()[0] : null;
    }
}
