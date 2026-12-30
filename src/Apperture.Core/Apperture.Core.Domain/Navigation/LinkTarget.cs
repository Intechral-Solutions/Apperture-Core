namespace Apperture.Core.Domain.Navigation;

/// <summary>
/// Where a link leads when it may be either an item or a page. Exactly one of the two is set. The client turns it
/// into a route.
/// </summary>
public sealed record LinkTarget(ItemLink? Item = null, PageLink? Page = null)
{
    public static LinkTarget ToItem(string type, string id, string? view = null) => new(Item: new ItemLink(type, id, view));

    public static LinkTarget ToPage(string pageKey, params PageLinkFilter[] filters) =>
        new(Page: new PageLink(pageKey, filters.Length == 0 ? null : filters));
}
