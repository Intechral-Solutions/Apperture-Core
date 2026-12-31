using Apperture.Core.Domain.Navigation;
using Apperture.Management.Client;
using Apperture.Management.Ui.Shared;
using Apperture.Management.Ui.Shared.Navigation;

namespace Apperture.Management.Ui.Client.Services;

/// <summary>
/// Names of the items in the trail. Each name is read as the item itself is read, so the server decides whether the
/// person may see it.
/// </summary>
public sealed class ItemNameService(IManagementClient client)
{
    private readonly Dictionary<TrailSubject, ItemName> _names = [];
    private readonly HashSet<TrailSubject> _loading = [];

    /// <summary>Raised when a name arrives.</summary>
    public event Action? Changed;

    /// <summary>What is known about the item, or null while nothing is.</summary>
    public ItemName? Find(TrailSubject subject) => _names.GetValueOrDefault(subject);

    /// <summary>Reads the names that are not known yet. A read that failed is tried again on the next call.</summary>
    public void Request(IEnumerable<TrailSubject> subjects)
    {
        foreach (var subject in subjects.Distinct().Where(s => !_names.ContainsKey(s)).ToList())
        {
            if (_loading.Add(subject))
                _ = LoadAsync(subject);
        }
    }

    /// <summary>The person is looking at the item itself and may change its name there.</summary>
    public void Forget(TrailSubject subject) => _names.Remove(subject);

    /// <summary>The name of a run: what it ran.</summary>
    public static string? NameOf(RunDetailDto? run) =>
        string.IsNullOrWhiteSpace(run?.ProcedureId) ? run?.ExecutionDefinitionId : run.ProcedureId;

    private async Task LoadAsync(TrailSubject subject)
    {
        ItemName? name = null;
        try
        {
            name = await ReadAsync(subject);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // The trail keeps showing the item's type.
        }
        finally
        {
            _loading.Remove(subject);
        }

        if (name is null)
            return;

        _names[subject] = name;
        Changed?.Invoke();
    }

    private async Task<ItemName?> ReadAsync(TrailSubject subject)
    {
        var id = subject.Id;
        switch (subject.PageKey)
        {
            case "integrations.detail": return Name(await client.GetIntegrationAsync(id), i => i.DisplayName);
            case "connections.detail": return Name(await client.GetConnectionAsync(id), c => c.Name);
            case "schedules.detail": return Name(await client.GetScheduleAsync(id), s => s.Name);
            case "runs.detail": return Name(await client.GetRunAsync(id), NameOf);
            case "applications.detail": return Name(await client.GetResourceContextAsync(id), a => a.Name);
            case "governance.users.detail": return Name(await client.GetUserAsync(id), u => u.DisplayName);
            case "governance.roles.detail": return Name(await client.GetRoleAsync(id), r => r.Name);
            case "modules.detail": return Name(await client.GetModuleAsync(id), m => m.Name);
            case "customers.detail": return Name(await client.GetDemoCustomerRecordAsync(id), DemoCustomerUiHelpers.CustomerDisplayName);
            case "attention.teams.detail": return Name(await client.GetOperationalTeamAsync(id), t => t.Name);
            case "contacts.detail": return Name(await client.GetManagedContactAsync(id), c => c.DisplayName);
            case "notifications.definitions.detail": return Name(await client.GetNotificationDefinitionAsync(id), d => d.DisplayName);
            case "notifications.instances.detail": return Name(await client.GetNotificationInstanceAsync(id), i => i.RenderedSubject);
            case "components.detail" when ItemLink.TrySplitNestedId(id, out var kind, out var nativeId):
                return Name(await client.GetComponentAsync(kind, nativeId), c => c.DisplayName);
            default: return null;
        }
    }

    private static ItemName? Name<T>(ItemRead<T> read, Func<T, string?> nameOf)
        where T : class =>
        read.Status switch
        {
            ItemReadStatus.Found when nameOf(read.Item!) is { } text && !string.IsNullOrWhiteSpace(text) => ItemName.Known(text.Trim()),
            ItemReadStatus.Missing => ItemName.Gone,
            ItemReadStatus.Forbidden => ItemName.Hidden,
            _ => null,
        };
}
