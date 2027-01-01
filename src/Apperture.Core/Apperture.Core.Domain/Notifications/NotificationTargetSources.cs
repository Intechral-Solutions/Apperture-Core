using Apperture.Core.Domain.Navigation;

namespace Apperture.Core.Domain.Notifications;

/// <summary>
/// What a notification template may open. The template names the kind of item, and the event that fires supplies its
/// id. A source is therefore only offered for an event that can supply the id.
/// </summary>
public static class NotificationTargetSources
{
    /// <summary>The notification opens nothing of its own. A variant uses it to drop the template's target.</summary>
    public const string None = "none";

    public const string Run = ItemTypes.Run;
    public const string Integration = ItemTypes.Integration;
    public const string Schedule = ItemTypes.Schedule;

    /// <summary>Every source that names an item, in the order they are offered.</summary>
    public static IReadOnlyList<string> Items { get; } = [Run, Integration, Schedule];

    /// <summary>The template variable that carries the id. An event that offers this variable can supply the source.</summary>
    public static string IdVariable(string source) => $"{source}.id";
}
