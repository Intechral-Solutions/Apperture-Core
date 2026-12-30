using System.Diagnostics.CodeAnalysis;

namespace Apperture.Core.Domain.Navigation;

/// <summary>
/// Names one item, and optionally one of its views, without naming a page address. The client alone turns it into
/// a route. A link grants nothing: the page it opens checks permission.
/// </summary>
/// <param name="Type">One of <see cref="ItemTypes"/>.</param>
/// <param name="Id">The item's own id.</param>
/// <param name="View">A view of the item, such as an integration's schedules. Null opens the item's main page.</param>
public sealed record ItemLink(string Type, string Id, string? View = null)
{
    public const int MaxIdLength = 128;
    private const int MaxViewLength = 64;
    private const char Separator = '~';

    /// <summary>
    /// Builds a link from untrusted or optional values. Returns false for an unknown type, an unsafe id or a
    /// malformed view.
    /// </summary>
    public static bool TryCreate(string? type, string? id, string? view, [NotNullWhen(true)] out ItemLink? link)
    {
        link = null;
        if (!ItemTypes.IsKnown(type) || !IsSafeId(id) || (view is not null && !IsViewName(view)))
            return false;

        link = new ItemLink(type!, id!, view);
        return true;
    }

    /// <summary>
    /// True for an id that cannot change where a link leads: at most <see cref="MaxIdLength"/> characters, no
    /// surrounding or control whitespace, and no path, query or scheme characters.
    /// </summary>
    public static bool IsSafeId([NotNullWhen(true)] string? id) =>
        !string.IsNullOrWhiteSpace(id)
        && id.Length <= MaxIdLength
        && id.IndexOfAny(['/', '\\', '?', '#', ':']) < 0
        && id != "."
        && !id.Contains("..", StringComparison.Ordinal)
        && !char.IsWhiteSpace(id[0])
        && !char.IsWhiteSpace(id[^1])
        && !id.Any(char.IsControl);

    /// <summary>
    /// The id of an item that is only known within another item, the outer id first. The inner id must not contain
    /// <c>~</c>.
    /// </summary>
    public static string NestedId(string outerId, string innerId) => $"{outerId}{Separator}{innerId}";

    /// <summary>Splits what <see cref="NestedId"/> joined. Returns false when either part is missing.</summary>
    public static bool TrySplitNestedId(string id, out string outerId, out string innerId)
    {
        var at = id.LastIndexOf(Separator);
        outerId = at > 0 ? id[..at] : "";
        innerId = at > 0 ? id[(at + 1)..] : "";
        return outerId.Length > 0 && innerId.Length > 0;
    }

    /// <summary>The compact form, <c>type~id</c> or <c>type~id~view</c>. <see cref="TryParse"/> reads it back.</summary>
    public string ToCompact() =>
        View is null
            ? $"{Escape(Type)}{Separator}{Escape(Id)}"
            : $"{Escape(Type)}{Separator}{Escape(Id)}{Separator}{Escape(View)}";

    /// <summary>Reads the compact form. Returns false for anything unknown or damaged.</summary>
    public static bool TryParse(string? compact, [NotNullWhen(true)] out ItemLink? link)
    {
        link = null;
        if (string.IsNullOrEmpty(compact))
            return false;

        var parts = compact.Split(Separator);
        if (parts.Length is < 2 or > 3)
            return false;

        return TryCreate(
            Uri.UnescapeDataString(parts[0]),
            Uri.UnescapeDataString(parts[1]),
            parts.Length == 3 ? Uri.UnescapeDataString(parts[2]) : null,
            out link);
    }

    // EscapeDataString leaves '~' alone because it is an unreserved character. Here it is the separator.
    private static string Escape(string value) => Uri.EscapeDataString(value).Replace("~", "%7E", StringComparison.Ordinal);

    private static bool IsViewName(string view) =>
        view.Length is > 0 and <= MaxViewLength
        && view.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}
