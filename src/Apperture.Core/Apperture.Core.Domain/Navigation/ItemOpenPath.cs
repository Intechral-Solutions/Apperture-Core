namespace Apperture.Core.Domain.Navigation;

/// <summary>
/// The permanent address of an item, for links kept outside the application such as those in an email. The client's
/// page at this address finds the item's current page, so the link still works after that page moves. The prefix is
/// reserved: no other page may use it.
/// </summary>
public static class ItemOpenPath
{
    public const string Prefix = "/open";

    public static string For(ItemLink link)
    {
        var path = $"{Prefix}/{Uri.EscapeDataString(link.Type)}/{Uri.EscapeDataString(link.Id)}";
        return link.View is null ? path : $"{path}/{Uri.EscapeDataString(link.View)}";
    }
}
