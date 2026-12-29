namespace Apperture.Core.Domain.Navigation;

/// <summary>One filter value on a <see cref="PageLink"/>.</summary>
public sealed record PageLinkFilter(string Name, string Value);

/// <summary>
/// Names a page that is not about one item, such as a list, optionally with filters. The client turns it into a
/// route and drops any filter the page does not declare.
/// </summary>
/// <param name="PageKey">One of <see cref="PageKeys"/>.</param>
/// <param name="Filters">Filters to apply. Null or empty opens the page unfiltered.</param>
public sealed record PageLink(string PageKey, IReadOnlyList<PageLinkFilter>? Filters = null);
