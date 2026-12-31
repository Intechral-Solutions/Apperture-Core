using Apperture.Management.Ui.Shared.Navigation;

namespace Apperture.Management.Ui.Shared.Models;

/// <summary>
/// Shell top-bar orientation: parent breadcrumb links plus page title/subtitle (title is not in the trail).
/// </summary>
public sealed record ManagementShellOrientation(
    IReadOnlyList<BreadcrumbItem> Parents,
    string? Title,
    string? Subtitle)
{
    /// <summary>True when the page was opened from the last parent. False when it is inside it.</summary>
    public bool OpenedFrom { get; init; }

    /// <summary>The item the page is the main page of, or null.</summary>
    public TrailSubject? Subject { get; init; }

    public static ManagementShellOrientation Empty { get; } = new([], null, null);
}
