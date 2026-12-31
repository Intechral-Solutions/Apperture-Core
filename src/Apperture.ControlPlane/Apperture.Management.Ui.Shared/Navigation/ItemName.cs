namespace Apperture.Management.Ui.Shared.Navigation;

/// <summary>What came of asking for an item's name.</summary>
public enum ItemNameStatus
{
    /// <summary>The person may see the item, and this is its name.</summary>
    Known,

    /// <summary>The person may not see the item. The trail shows its type without a link.</summary>
    Hidden,

    /// <summary>The item no longer exists. The trail leaves it out.</summary>
    Gone,
}

/// <param name="Status">What is known.</param>
/// <param name="Text">The name. Set only when <paramref name="Status"/> is <see cref="ItemNameStatus.Known"/>.</param>
public sealed record ItemName(ItemNameStatus Status, string? Text = null)
{
    public static ItemName Hidden { get; } = new(ItemNameStatus.Hidden);

    public static ItemName Gone { get; } = new(ItemNameStatus.Gone);

    public static ItemName Known(string text) => new(ItemNameStatus.Known, text);
}
