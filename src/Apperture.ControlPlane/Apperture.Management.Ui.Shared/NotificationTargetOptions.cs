using Apperture.Core.Domain.Notifications;
using Apperture.Management.Client;
using Apperture.Management.Ui.Shared.Navigation;

namespace Apperture.Management.Ui.Shared;

/// <summary>What a template's author can choose for the notification to open.</summary>
public static class NotificationTargetOptions
{
    /// <summary>The kinds of item this event says it is about. Empty until an event is chosen.</summary>
    public static IReadOnlyList<string> Sources(PlatformEventCatalogEntryDto? entry) =>
        NotificationTargetSources.Items
            .Where(s => entry?.TemplateVariables.Contains(NotificationTargetSources.IdVariable(s), StringComparer.Ordinal) == true)
            .ToList();

    /// <summary>The other pages an item of this kind has.</summary>
    public static IReadOnlyList<(string View, string Label)> Views(string? source) =>
        NavigationRegistry.Pages
            .Where(p => p.ItemType == source && p.ItemView is not null && p.AliasOf is null)
            .Select(p => (p.ItemView!, p.Title))
            .ToList();

    public static string SourceLabel(string source) => source switch
    {
        NotificationTargetSources.Run => "Run",
        NotificationTargetSources.Integration => "Integration",
        NotificationTargetSources.Schedule => "Schedule",
        _ => source,
    };

    /// <summary>What a preview says the notification opens, or null when it opens nothing of its own.</summary>
    public static string? Describe(string? source, string? view)
    {
        if (string.IsNullOrEmpty(source) || source == NotificationTargetSources.None)
            return null;

        var label = Views(source).FirstOrDefault(v => v.View == view).Label;
        return label is null ? SourceLabel(source) : $"{SourceLabel(source)}, {label}";
    }
}
