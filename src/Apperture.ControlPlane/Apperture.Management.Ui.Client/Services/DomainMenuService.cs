using Apperture.Management.Ui.Shared.Models;
using Apperture.Management.Ui.Shared;
using Apperture.Management.Ui.Shared.Options;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace Apperture.Management.Ui.Client.Services;

/// <summary>
/// Service for loading and managing Control Panel navigation menus.
/// Loads from configured source (API endpoint), caches in memory.
/// </summary>
public class DomainMenuService
{
    private readonly HttpClient _http;
    private readonly string _jsonSource;
    private readonly ILogger<DomainMenuService> _logger;

    // Seeded so NavRail first paint has stable @key domains (no empty→full remount). Names only: the entries depend on
    // what the person may use, and only the server knows that.
    private Dictionary<string, DomainMenu> _menus = SeedDomains();
    private DateTime? _lastLoaded;
    private bool _hasFetchedFromSource;

    /// <summary>
    /// Serializes menu loads so concurrent callers (e.g. MainLayout kickoff + hamburger)
    /// all await the same fetch.
    /// </summary>
    private readonly SemaphoreSlim _menuLoadLock = new(1, 1);
    private readonly TaskCompletionSource _firstFetchTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Raised after a load changes what the rail shows, so shell chrome can rebuild.</summary>
    public event Action? Changed;

    /// <summary>
    /// Completes after the first <see cref="LoadMenusAsync"/> attempt finishes (success or failure).
    /// Pages await this before their own HTTP so Body SHC does not race the shell menu wave.
    /// </summary>
    public Task WhenFetchedAsync() => _firstFetchTcs.Task;

    public DomainMenuService(HttpClient http, IOptions<ControlPanelMenuOptions> options, ILogger<DomainMenuService> logger)
    {
        _http = http;
        _jsonSource = options.Value.JsonSource;
        _logger = logger;
    }

    /// <summary>
    /// Loads menus from the configured source once. After a failure the next call tries again.
    /// The seeded domains do not count as a completed fetch.
    /// </summary>
    public async Task LoadMenusAsync()
    {
        var notify = false;
        await _menuLoadLock.WaitAsync();
        try
        {
            // Real cache hit — do not re-notify.
            if (_hasFetchedFromSource)
                return;

            // Fetch and deserialize explicitly so we can fully control the JSON options and
            // reliably detect "successful but useless" responses (e.g., domain entries that
            // deserialize but end up with empty `Items` lists).
            var json = await _http.GetStringAsync(_jsonSource);

            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            };

            var dict = JsonSerializer.Deserialize<Dictionary<string, DomainMenu>>(json, options);

            if (dict is not null && dict.Values.Any(d => d is not null && d.Items.Count > 0))
            {
                notify = LoadFailed || !MiddleDomainsEqual(_menus, dict);
                _menus = dict;
                _lastLoaded = DateTime.UtcNow;
                _hasFetchedFromSource = true;
                LoadFailed = false;
                Version++;
                _logger.LogInformation("Loaded {Count} domain menus: {Domains}",
                    _menus.Count,
                    string.Join(", ", _menus.Keys));
            }
            else
            {
                _logger.LogWarning("Menus response from {Source} did not contain usable items.", _jsonSource);
                notify = MarkFailed();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error loading menus from {Source}", _jsonSource);
            notify = MarkFailed();
        }
        finally
        {
            _menuLoadLock.Release();
        }

        _firstFetchTcs.TrySetResult();

        if (!notify)
            return;

        // Defer so subscribers are not inside LoadMenusAsync / OnAfterRender when they SHC.
        await Task.Yield();
        Changed?.Invoke();
    }

    /// <summary>
    /// True when the last attempt failed and no menu was ever received. The shell then offers Retry. It never falls
    /// back to the unfiltered platform menu, which lists entries the person may not be allowed to use.
    /// </summary>
    public bool LoadFailed { get; private set; }

    /// <summary>Changes each time the menus or their load state change.</summary>
    public int Version { get; private set; }

    /// <summary>Records a failed load. Returns true the first time, when the shell has something new to show.</summary>
    private bool MarkFailed()
    {
        if (LoadFailed)
            return false;

        LoadFailed = true;
        Version++;
        return true;
    }

    private static Dictionary<string, DomainMenu> SeedDomains() =>
        ControlPanelMenuDefinitions.GetDefaultMenus().Keys
            .ToDictionary(name => name, _ => new DomainMenu(), StringComparer.OrdinalIgnoreCase);

    public DateTime? LastLoaded => _lastLoaded;

    public IEnumerable<string> GetValidDomains() => _menus.Keys;

    /// <summary>
    /// Domains to render in the middle dynamic rail. Excludes Dashboard and Config (custom zone owners).
    /// </summary>
    public IEnumerable<string> GetMiddleDomains() =>
        SectionOwnerConstants.GetMiddleDomains(_menus.Keys);

    public DomainMenu? GetDomain(string domainName) =>
        _menus.TryGetValue(domainName, out var def) ? def : null;

    private static bool MiddleDomainsEqual(
        IReadOnlyDictionary<string, DomainMenu> left,
        IReadOnlyDictionary<string, DomainMenu> right)
    {
        var leftKeys = SectionOwnerConstants.GetMiddleDomains(left.Keys)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var rightKeys = SectionOwnerConstants.GetMiddleDomains(right.Keys)
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (leftKeys.Length != rightKeys.Length)
            return false;

        for (var i = 0; i < leftKeys.Length; i++)
        {
            if (!string.Equals(leftKeys[i], rightKeys[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }
}
