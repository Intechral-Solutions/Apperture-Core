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
    private static readonly Dictionary<string, Func<IManagementClient, string, Task<ItemName?>>> Readers = new(StringComparer.Ordinal)
    {
        ["integrations.detail"] = async (client, id) => Name(await client.GetIntegrationAsync(id), i => i.DisplayName),
        ["connections.detail"] = async (client, id) => Name(await client.GetConnectionAsync(id), c => c.Name),
        ["schedules.detail"] = async (client, id) => Name(await client.GetScheduleAsync(id), s => s.Name),
        ["runs.detail"] = async (client, id) => Name(await client.GetRunAsync(id), NameOf),
        ["applications.detail"] = async (client, id) => Name(await client.GetResourceContextAsync(id), a => a.Name),
        ["governance.users.detail"] = async (client, id) => Name(await client.GetUserAsync(id), u => u.DisplayName),
        ["governance.roles.detail"] = async (client, id) => Name(await client.GetRoleAsync(id), r => r.Name),
        ["modules.detail"] = async (client, id) => Name(await client.GetModuleAsync(id), m => m.Name),
        ["customers.detail"] = async (client, id) => Name(await client.GetDemoCustomerRecordAsync(id), DemoCustomerUiHelpers.CustomerDisplayName),
        ["attention.teams.detail"] = async (client, id) => Name(await client.GetOperationalTeamAsync(id), t => t.Name),
        ["contacts.detail"] = async (client, id) => Name(await client.GetManagedContactAsync(id), c => c.DisplayName),
        ["notifications.definitions.detail"] = async (client, id) => Name(await client.GetNotificationDefinitionAsync(id), d => d.DisplayName),
        ["notifications.instances.detail"] = async (client, id) => Name(await client.GetNotificationInstanceAsync(id), i => i.RenderedSubject),
        ["components.detail"] = async (client, id) => ItemLink.TrySplitNestedId(id, out var kind, out var nativeId)
            ? Name(await client.GetComponentAsync(kind, nativeId), c => c.DisplayName)
            : null,
    };

    private readonly Dictionary<TrailSubject, ItemName> _names = [];

    // The value tells one read of an item from a later one.
    private readonly Dictionary<TrailSubject, object> _loading = [];

    /// <summary>Raised when a name arrives.</summary>
    public event Action? Changed;

    /// <summary>What is known about the item, or null while nothing is.</summary>
    public ItemName? Find(TrailSubject subject) => _names.GetValueOrDefault(subject);

    /// <summary>Reads the names that are not known yet. A read that failed is tried again on the next call.</summary>
    public void Request(IEnumerable<TrailSubject> subjects)
    {
        foreach (var subject in subjects.Distinct().Where(s => !_names.ContainsKey(s)).ToList())
        {
            var read = new object();
            if (_loading.TryAdd(subject, read))
                _ = LoadAsync(subject, read);
        }
    }

    /// <summary>The person is looking at the item itself and may change its name there.</summary>
    public void Forget(TrailSubject subject)
    {
        _names.Remove(subject);
        _loading.Remove(subject);
    }

    /// <summary>Keys of the pages whose item has a name to read.</summary>
    public static IReadOnlyCollection<string> NamedPages => Readers.Keys;

    /// <summary>The name of a run: what it ran.</summary>
    public static string? NameOf(RunDetailDto? run) =>
        string.IsNullOrWhiteSpace(run?.ProcedureId) ? run?.ExecutionDefinitionId : run.ProcedureId;

    private async Task LoadAsync(TrailSubject subject, object read)
    {
        ItemName? name = null;
        var isLatest = false;
        try
        {
            name = Readers.TryGetValue(subject.PageKey, out var reader) ? await reader(client, subject.Id) : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // The trail keeps showing the item's type.
        }
        finally
        {
            isLatest = _loading.GetValueOrDefault(subject) == read;
            if (isLatest)
                _loading.Remove(subject);
        }

        // After a visit or a newer read, this answer may be old.
        if (name is null || !isLatest)
            return;

        _names[subject] = name;
        Changed?.Invoke();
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
