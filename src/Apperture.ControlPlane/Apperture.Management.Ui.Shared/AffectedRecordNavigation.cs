using System.Text;
using Apperture.Management.Ui.Shared.Models;

namespace Apperture.Management.Ui.Shared;

/// <summary>
/// UIX-3 — centralized affected-record URL contract (group/item/q).
/// </summary>
public static class AffectedRecordNavigation
{
    public const string GroupParam = "group";
    public const string ItemParam = "item";
    public const string SearchParam = "q";

    public static string BuildAffectedRunUrl(
        string runId,
        string? operationGroupId = null,
        string? operationItemId = null,
        string? searchQuery = null)
    {
        if (string.IsNullOrWhiteSpace(runId))
            return "/runs";

        var path = ProcedureLaunchOperatorUiHelpers.GetRunDetailHref(runId.Trim());
        var pairs = new List<(string Key, string Value)>();

        if (!string.IsNullOrWhiteSpace(operationGroupId))
            pairs.Add((GroupParam, operationGroupId.Trim()));
        if (!string.IsNullOrWhiteSpace(operationItemId))
            pairs.Add((ItemParam, operationItemId.Trim()));
        if (!string.IsNullOrWhiteSpace(searchQuery))
            pairs.Add((SearchParam, searchQuery.Trim()));

        return AppendQuery(path, pairs);
    }

    public static bool TryParseAffectedRecordNavigation(
        string? navigationUri,
        out AffectedRecordAnchor anchor)
    {
        anchor = AffectedRecordAnchor.Empty;

        if (string.IsNullOrWhiteSpace(navigationUri))
            return false;

        if (!TryGetQuery(navigationUri, out var query))
            return false;

        var group = GetQueryValue(query, GroupParam);
        var item = GetQueryValue(query, ItemParam);
        var q = GetQueryValue(query, SearchParam);

        anchor = new AffectedRecordAnchor(
            OperationGroupId: NullIfWhiteSpace(group),
            OperationItemId: NullIfWhiteSpace(item),
            SearchQuery: NullIfWhiteSpace(q));

        return !anchor.IsEmpty;
    }

    /// <summary>
    /// Operator-facing link label for a Demo Customer source based on available identifiers.
    /// </summary>
    public static string ResolveDemoCustomerSourceLinkLabel(
        string? runId,
        string? operationGroupId,
        string? operationItemId)
    {
        if (string.IsNullOrWhiteSpace(runId))
            return "Open run";

        if (!string.IsNullOrWhiteSpace(operationGroupId) && !string.IsNullOrWhiteSpace(operationItemId))
            return "Open affected record";

        if (!string.IsNullOrWhiteSpace(operationGroupId))
            return "Open affected group";

        return "Open run";
    }

    /// <summary>The run a customer's record came from, opened at that record. Null without a run.</summary>
    public static string? BuildDemoCustomerSourceHref(
        string? runId,
        string? operationGroupId,
        string? operationItemId) =>
        string.IsNullOrWhiteSpace(runId)
            ? null
            : BuildAffectedRunUrl(runId, NullIfWhiteSpace(operationGroupId), NullIfWhiteSpace(operationItemId));

    public static string FormatOperationItemElementId(string operationItemId) =>
        "operation-item-" + Uri.EscapeDataString(operationItemId.Trim());

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool TryGetQuery(string navigationUri, out Dictionary<string, string> query)
    {
        query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!TryGetPathAndQuery(navigationUri, out _, out query))
            return false;
        return query.Count > 0;
    }

    private static bool TryGetPathAndQuery(
        string navigationUri,
        out string path,
        out Dictionary<string, string> query)
    {
        path = "/";
        query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var raw = navigationUri.Trim();
        // Only an explicit http(s) URI is absolute. On Unix, Uri.TryCreate("/runs/r1?from=x", Absolute)
        // succeeds as a file URI and percent-encodes '?' and '#' into AbsolutePath, which drops the query.
        if (AppNavigationUri.TryGetHttpAbsolute(raw, out var absolute))
        {
            path = string.IsNullOrEmpty(absolute.AbsolutePath) ? "/" : absolute.AbsolutePath;
            ParseQueryInto(absolute.Query, query);
            return true;
        }

        var fragment = raw.IndexOf('#', StringComparison.Ordinal);
        if (fragment >= 0)
            raw = raw[..fragment];

        var qIndex = raw.IndexOf('?', StringComparison.Ordinal);
        if (qIndex >= 0)
        {
            path = qIndex == 0 ? "/" : raw[..qIndex];
            ParseQueryInto(raw[qIndex..], query);
        }
        else
        {
            path = raw.Length == 0 ? "/" : raw;
        }

        if (!path.StartsWith('/'))
            path = "/" + path;

        return true;
    }

    private static void ParseQueryInto(string? queryString, Dictionary<string, string> target)
    {
        if (string.IsNullOrWhiteSpace(queryString))
            return;

        var q = queryString.StartsWith('?') ? queryString[1..] : queryString;
        foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            string key;
            string value;
            if (eq < 0)
            {
                key = Uri.UnescapeDataString(part);
                value = "";
            }
            else
            {
                key = Uri.UnescapeDataString(part[..eq]);
                value = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
            }

            if (string.IsNullOrWhiteSpace(key))
                continue;

            // First key wins — avoid duplicate-key ambiguity.
            if (!target.ContainsKey(key))
                target[key] = value;
        }
    }

    private static string? GetQueryValue(IReadOnlyDictionary<string, string> query, string key) =>
        query.TryGetValue(key, out var value) ? value : null;

    private static string AppendQuery(string path, IEnumerable<(string Key, string Value)> pairs)
    {
        var sb = new StringBuilder(path);
        var first = true;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in pairs)
        {
            if (string.IsNullOrWhiteSpace(key) || !seen.Add(key))
                continue;

            sb.Append(first ? '?' : '&');
            first = false;
            sb.Append(Uri.EscapeDataString(key));
            sb.Append('=');
            sb.Append(Uri.EscapeDataString(value));
        }

        return sb.ToString();
    }
}
