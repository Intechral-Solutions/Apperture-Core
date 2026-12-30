using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Apperture.Core.Domain.Workflow;
using Apperture.RuntimePlane.Abstractions;

namespace Apperture.Management.Client;

public sealed class ManagementClient : IManagementClient
{
    /// <summary>
    /// Matches ASP.NET Core default JSON (camelCase) and tolerates casing drift so capability flags deserialize
    /// reliably; otherwise all booleans default to false and the UI caches deny-all.
    /// </summary>
    private static readonly JsonSerializerOptions ApiJsonReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>
    /// Serialize request DTO property names as camelCase; keep dictionary keys literal so connector field keys are not rewritten.
    /// </summary>
    private static readonly JsonSerializerOptions ApiJsonWriteOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;

    public ManagementClient(HttpClient http) => _http = http;

    public async Task<IReadOnlyList<ModuleDto>> GetModulesAsync(CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<ModuleDto[]>("modules", cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<ModuleDto>();
    }

    public async Task<ModuleDto?> GetModuleAsync(string moduleId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<ModuleDto>($"modules/{moduleId}", cancellationToken).ConfigureAwait(false);
    }

    public Task<ModuleLifecycleActionResultDto> InstallModuleAsync(string moduleId, CancellationToken cancellationToken = default)
        => PostModuleLifecycleActionAsync($"modules/{moduleId}/install", moduleId, "install", cancellationToken);

    public Task<ModuleLifecycleActionResultDto> EnableModuleAsync(string moduleId, CancellationToken cancellationToken = default)
        => PostModuleLifecycleActionAsync($"modules/{moduleId}/enable", moduleId, "enable", cancellationToken);

    public Task<ModuleLifecycleActionResultDto> DisableModuleAsync(string moduleId, CancellationToken cancellationToken = default)
        => PostModuleLifecycleActionAsync($"modules/{moduleId}/disable", moduleId, "disable", cancellationToken);

    public Task<ModuleLifecycleActionResultDto> UninstallModuleAsync(string moduleId, CancellationToken cancellationToken = default)
        => PostModuleLifecycleActionAsync($"modules/{moduleId}/uninstall", moduleId, "uninstall", cancellationToken);

    public async Task<IReadOnlyList<WorkflowDto>> GetWorkflowsAsync(string moduleId, CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<WorkflowDto[]>($"modules/{moduleId}/workflows", cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<WorkflowDto>();
    }

    public async Task<StartWorkflowResult> StartWorkflowAsync(
        string workflowId,
        string integrationId,
        IReadOnlyDictionary<string, object?>? parameters,
        string? idempotencyKey,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(integrationId))
            throw new ArgumentException("IntegrationId is required for manual workflow starts.", nameof(integrationId));

        var response = await _http.PostAsJsonAsync(
            $"workflows/{workflowId}/start",
            new { parameters, idempotencyKey, correlationId, integrationId },
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<StartWorkflowResult>(cancellationToken).ConfigureAwait(false);
        return result ?? new StartWorkflowResult(Guid.NewGuid().ToString("N"), "unknown", workflowId, "requested");
    }

    public async Task<IReadOnlyList<RunSummaryDto>> GetRunsAsync(CancellationToken cancellationToken = default)
    {
        return await GetRunsAsync(filter: null, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RunSummaryDto>> GetRunsAsync(RunQueryFilter? filter, CancellationToken cancellationToken = default)
    {
        var query = BuildRunsQuery(filter);
        var list = await _http.GetFromJsonAsync<RunSummaryDto[]>($"runs{query}", cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<RunSummaryDto>();
    }

    public async Task<RunDetailDto?> GetRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<RunDetailDto>($"runs/{runId}", cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ControlActionAvailabilityDto>> GetRunActionsAsync(string runId, CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<ControlActionAvailabilityDto[]>($"runs/{runId}/actions", cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<ControlActionAvailabilityDto>();
    }

    public async Task<RunTimelineDto?> GetRunTimelineAsync(string runId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<RunTimelineDto>($"runs/{runId}/timeline", cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OperationGroupSummaryDto>?> GetRunOperationGroupsAsync(
        string runId,
        CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<IReadOnlyList<OperationGroupSummaryDto>>(
            $"runs/{Uri.EscapeDataString(runId)}/operation-groups",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationItemPageDto?> GetRunOperationGroupItemsAsync(
        string runId,
        string operationGroupId,
        OperationItemListFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        filter ??= new OperationItemListFilter();
        var qs = new List<string>
        {
            $"skip={filter.Skip}",
            $"take={filter.Take}",
        };
        if (!string.IsNullOrWhiteSpace(filter.Status))
            qs.Add($"status={Uri.EscapeDataString(filter.Status)}");
        if (filter.RetryableOnly is not null)
            qs.Add($"retryableOnly={filter.RetryableOnly.Value.ToString().ToLowerInvariant()}");
        if (!string.IsNullOrWhiteSpace(filter.Q))
            qs.Add($"q={Uri.EscapeDataString(filter.Q)}");

        var path =
            $"runs/{Uri.EscapeDataString(runId)}/operation-groups/{Uri.EscapeDataString(operationGroupId)}/items?{string.Join("&", qs)}";
        return await _http.GetFromJsonAsync<OperationItemPageDto>(path, cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationItemRetryAttemptDto?> RetryOperationItemAsync(
        string runId,
        string operationItemId,
        RequestOperationItemRetryDto request,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"runs/{Uri.EscapeDataString(runId)}/operation-items/{Uri.EscapeDataString(operationItemId)}/retry",
            request,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var message = TryReadApiErrorMessage(body)
                          ?? $"Retry request failed ({(int)response.StatusCode}).";
            throw new HttpRequestException(message, inner: null, statusCode: response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<OperationItemRetryAttemptDto>(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<BulkRetryOperationItemsResult?> BulkRetryOperationItemsAsync(
        string runId,
        string operationGroupId,
        BulkRetryOperationItemsRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"runs/{Uri.EscapeDataString(runId)}/operation-groups/{Uri.EscapeDataString(operationGroupId)}/items/retry",
            request,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var message = TryReadApiErrorMessage(body)
                          ?? $"Bulk retry failed ({(int)response.StatusCode}).";
            throw new HttpRequestException(message, inner: null, statusCode: response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<BulkRetryOperationItemsResult>(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<BulkAcknowledgeOperationItemsResult?> AcknowledgeOperationItemsAsync(
        string runId,
        string operationGroupId,
        BulkAcknowledgeOperationItemsRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"runs/{Uri.EscapeDataString(runId)}/operation-groups/{Uri.EscapeDataString(operationGroupId)}/items/acknowledge",
            request,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var message = TryReadApiErrorMessage(body)
                          ?? $"Acknowledge failed ({(int)response.StatusCode}).";
            throw new HttpRequestException(message, inner: null, statusCode: response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<BulkAcknowledgeOperationItemsResult>(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<BulkReopenOperationItemsResult?> ReopenOperationItemAttentionAsync(
        string runId,
        string operationGroupId,
        BulkReopenOperationItemsRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"runs/{Uri.EscapeDataString(runId)}/operation-groups/{Uri.EscapeDataString(operationGroupId)}/items/reopen-attention",
            request,
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var message = TryReadApiErrorMessage(body)
                          ?? $"Reopen attention failed ({(int)response.StatusCode}).";
            throw new HttpRequestException(message, inner: null, statusCode: response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<BulkReopenOperationItemsResult>(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<OperationItemRetryAttemptDto>?> GetOperationItemRetriesAsync(
        string runId,
        string operationItemId,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync(
            $"runs/{Uri.EscapeDataString(runId)}/operation-items/{Uri.EscapeDataString(operationItemId)}/retries",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var message = TryReadApiErrorMessage(body)
                          ?? $"Retry history request failed ({(int)response.StatusCode}).";
            throw new HttpRequestException(message, inner: null, statusCode: response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<IReadOnlyList<OperationItemRetryAttemptDto>>(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<DemoCustomerRecordPageDto?> GetDemoCustomerRecordsAsync(
        DemoCustomerRecordListFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        filter ??= new DemoCustomerRecordListFilter();
        var qs = new List<string>
        {
            $"skip={filter.Skip}",
            $"take={filter.Take}",
        };
        if (!string.IsNullOrWhiteSpace(filter.Q))
            qs.Add($"q={Uri.EscapeDataString(filter.Q.Trim())}");
        if (!string.IsNullOrWhiteSpace(filter.SourceKind))
            qs.Add($"sourceKind={Uri.EscapeDataString(filter.SourceKind.Trim())}");
        if (filter.HasConflict is not null)
            qs.Add($"hasConflict={filter.HasConflict.Value.ToString().ToLowerInvariant()}");

        var path = $"demo/business-records/customers?{string.Join("&", qs)}";
        using var response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content
            .ReadFromJsonAsync<DemoCustomerRecordPageDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<DemoCustomerRecordDto?> GetDemoCustomerRecordAsync(
        string businessKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(businessKey))
            throw new ArgumentException("Business key is required.", nameof(businessKey));

        var path = $"demo/business-records/customers/{Uri.EscapeDataString(businessKey.Trim())}";
        using var response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content
            .ReadFromJsonAsync<DemoCustomerRecordDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<DemoCustomerActivityPageDto?> GetDemoCustomerActivityAsync(
        string businessKey,
        DemoCustomerActivityFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(businessKey))
            throw new ArgumentException("Business key is required.", nameof(businessKey));

        filter ??= new DemoCustomerActivityFilter();
        var qs = new List<string>
        {
            $"skip={Math.Max(0, filter.Skip)}",
            $"take={(filter.Take <= 0 ? 25 : filter.Take)}",
            $"attentionOnly={filter.AttentionOnly.ToString().ToLowerInvariant()}",
        };
        if (!string.IsNullOrWhiteSpace(filter.SourceKind))
            qs.Add($"sourceKind={Uri.EscapeDataString(filter.SourceKind.Trim())}");
        if (!string.IsNullOrWhiteSpace(filter.Status))
            qs.Add($"status={Uri.EscapeDataString(filter.Status.Trim())}");
        if (!string.IsNullOrWhiteSpace(filter.Q))
            qs.Add($"q={Uri.EscapeDataString(filter.Q.Trim())}");
        if (filter.LookbackDays is > 0)
            qs.Add($"lookbackDays={filter.LookbackDays.Value}");

        var path =
            $"demo/business-records/customers/{Uri.EscapeDataString(businessKey.Trim())}/activity?{string.Join("&", qs)}";
        using var response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content
            .ReadFromJsonAsync<DemoCustomerActivityPageDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<DemoCustomerActivitySummaryDto?> GetDemoCustomerActivitySummaryAsync(
        string businessKey,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(businessKey))
            throw new ArgumentException("Business key is required.", nameof(businessKey));

        var path =
            $"demo/business-records/customers/{Uri.EscapeDataString(businessKey.Trim())}/activity/summary";
        using var response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content
            .ReadFromJsonAsync<DemoCustomerActivitySummaryDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    private static string? TryReadApiErrorMessage(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
            return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("error", out var error) && error.ValueKind == System.Text.Json.JsonValueKind.String)
            {
                var text = error.GetString();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    if (root.TryGetProperty("errorCode", out var code)
                        && code.ValueKind == System.Text.Json.JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(code.GetString()))
                    {
                        return $"{text} ({code.GetString()})";
                    }

                    return text;
                }
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // fall through
        }

        return null;
    }

    public async Task<CancelRunResult> CancelRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"runs/{runId}/cancel", content: null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CancelRunResult>(cancellationToken).ConfigureAwait(false);
        return result ?? new CancelRunResult(runId, "cancel_requested");
    }

    public async Task<RetryRunResult> RetryRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"runs/{runId}/retry", content: null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<RetryRunResult>(cancellationToken).ConfigureAwait(false);
        return result ?? new RetryRunResult(runId, Guid.NewGuid().ToString("N"), "unknown", "unknown", "requested", runId);
    }

    public async Task<ExternalControlResult> ParkRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"runs/{runId}/park", content: null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ExternalControlResult>(cancellationToken).ConfigureAwait(false);
        return result ?? new ExternalControlResult(runId, "unknown", "unknown", WorkflowExternalControlKindNames.Park, "queued", "running", null);
    }

    public async Task<ExternalControlResult> ResumeRunAsync(string runId, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"runs/{runId}/resume", content: null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<ExternalControlResult>(cancellationToken).ConfigureAwait(false);
        return result ?? new ExternalControlResult(runId, "unknown", "unknown", WorkflowExternalControlKindNames.Resume, "queued", "parked", null);
    }

    public async Task<IReadOnlyList<OperationDefinitionDto>> GetOperationsAsync(CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<OperationDefinitionDto[]>("operations", cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<OperationDefinitionDto>();
    }

    public async Task<OperationDefinitionDto?> GetOperationAsync(string operationDefinitionId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<OperationDefinitionDto>($"operations/{operationDefinitionId}", cancellationToken).ConfigureAwait(false);
    }

    public async Task<ControlCenterDto> GetControlCenterAsync(string? resourceContextId = null, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(resourceContextId) ? "control/center" : $"control/center?resourceContextId={Uri.EscapeDataString(resourceContextId)}";
        using var response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var dto = await response.Content.ReadFromJsonAsync<ControlCenterDto>(cancellationToken: cancellationToken).ConfigureAwait(false);
        return dto ?? new ControlCenterDto([], [], []);
    }

    public async Task<InventoryQueryResult> GetInventoryAsync(
        string mode = "resources",
        string? type = null,
        string? q = null,
        string? status = null,
        string? sort = null,
        int take = 100,
        string? context = null,
        CancellationToken cancellationToken = default)
    {
        var pairs = new List<string>
        {
            $"mode={Uri.EscapeDataString(mode)}",
            $"take={take.ToString(CultureInfo.InvariantCulture)}"
        };
        Add(pairs, "type", type);
        Add(pairs, "q", q);
        Add(pairs, "status", status);
        Add(pairs, "sort", sort);
        Add(pairs, "context", context);
        var query = "?" + string.Join("&", pairs);
        var dto = await _http.GetFromJsonAsync<InventoryQueryResult>(
            $"inventory{query}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return dto ?? new InventoryQueryResult([], []);
    }

    public async Task<ComponentCatalogResultDto> GetComponentsAsync(
        string? kind = null,
        string? origin = null,
        string? moduleId = null,
        string? q = null,
        int take = 200,
        CancellationToken cancellationToken = default)
    {
        var pairs = new List<string> { $"take={take.ToString(CultureInfo.InvariantCulture)}" };
        Add(pairs, "kind", kind);
        Add(pairs, "origin", origin);
        Add(pairs, "moduleId", moduleId);
        Add(pairs, "q", q);
        using var response = await _http.GetAsync($"components?{string.Join("&", pairs)}", cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var dto = await response.Content.ReadFromJsonAsync<ComponentCatalogResultDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return dto ?? new ComponentCatalogResultDto([], [], [], 0);
    }

    public async Task<ComponentDetailDto?> GetComponentAsync(string kind, string nativeId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"components/{Uri.EscapeDataString(kind)}/{Uri.EscapeDataString(nativeId)}",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<ComponentDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<DashboardDefaultDto> GetDashboardDefaultAsync(CancellationToken cancellationToken = default)
    {
        var dto = await _http.GetFromJsonAsync<DashboardDefaultDto>("dashboard/default", cancellationToken).ConfigureAwait(false);
        return dto ?? new DashboardDefaultDto("shared-platform-operator", "Platform Summary", []);
    }

    public async Task<HostEffectiveModuleSnapshotDto> GetRuntimeCompositionAsync(CancellationToken cancellationToken = default)
    {
        var dto = await _http.GetFromJsonAsync<HostEffectiveModuleSnapshotDto>(
            "control/runtime-composition",
            cancellationToken).ConfigureAwait(false);
        return dto ?? new HostEffectiveModuleSnapshotDto(
            DateTimeOffset.UtcNow,
            [],
            [],
            [],
            [],
            []);
    }

    public async Task<IReadOnlyList<RuntimeControlRequestDto>> GetRuntimeShutdownRequestsAsync(
        string runtimeId,
        CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<RuntimeControlRequestDto[]>(
            $"runtime-instances/{runtimeId}/controls/shutdown/requests",
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<RuntimeControlRequestDto>();
    }

    public async Task<AuditTimelinePageDto> GetAuditTimelineAsync(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        string? actor = null,
        string? actionPrefix = null,
        string? moduleId = null,
        string? scheduleId = null,
        string? runId = null,
        string? outcome = null,
        int pageSize = 50,
        string? continuationToken = null,
        string? resourceContextId = null,
        CancellationToken cancellationToken = default)
    {
        var pairs = new List<string>();
        if (fromUtc is not null)
            pairs.Add($"fromUtc={Uri.EscapeDataString(fromUtc.Value.ToString("o"))}");
        if (toUtc is not null)
            pairs.Add($"toUtc={Uri.EscapeDataString(toUtc.Value.ToString("o"))}");
        Add(pairs, "actor", actor);
        Add(pairs, "actionPrefix", actionPrefix);
        Add(pairs, "moduleId", moduleId);
        Add(pairs, "scheduleId", scheduleId);
        Add(pairs, "runId", runId);
        Add(pairs, "outcome", outcome);
        Add(pairs, "resourceContextId", resourceContextId);
        pairs.Add($"pageSize={pageSize}");
        Add(pairs, "continuationToken", continuationToken);

        var query = pairs.Count > 0 ? "?" + string.Join("&", pairs) : "";
        var dto = await _http.GetFromJsonAsync<AuditTimelinePageDto>(
            $"control/audit{query}",
            cancellationToken).ConfigureAwait(false);
        return dto ?? new AuditTimelinePageDto([], null);
    }

    public async Task<AuditTimelineEntryDto?> GetAuditEntryAsync(string id, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<AuditTimelineEntryDto>(
            $"control/audit/{Uri.EscapeDataString(id)}",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<RuntimeHealthSnapshotDto?> GetRuntimeHealthAsync(
        string? runtimePlaneId = "local",
        int blockedDeferredWindowHours = 24,
        int scheduleFailureWindowHours = 24,
        CancellationToken cancellationToken = default)
    {
        var query = $"?runtimePlaneId={Uri.EscapeDataString(runtimePlaneId ?? "local")}&blockedDeferredWindowHours={blockedDeferredWindowHours}&scheduleFailureWindowHours={scheduleFailureWindowHours}";
        using var response = await _http.GetAsync($"control/runtime-health{query}", cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<RuntimeHealthSnapshotDto>(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<SchedulerStatusSnapshotDto?> GetSchedulerStatusAsync(
        string? runtimePlaneId = "local",
        CancellationToken cancellationToken = default)
    {
        var query = $"?runtimePlaneId={Uri.EscapeDataString(runtimePlaneId ?? "local")}";
        using var response = await _http.GetAsync($"control/scheduler-status{query}", cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<SchedulerStatusSnapshotDto>(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ConnectionDto>> GetConnectionsAsync(string? contextId = null, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(contextId) ? "connections" : $"connections?contextId={Uri.EscapeDataString(contextId)}";
        var list = await _http.GetFromJsonAsync<ConnectionDto[]>(path, ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<ConnectionDto>();
    }

    public async Task<ConnectionDto?> GetConnectionAsync(string id, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<ConnectionDto>(
            $"connections/{Uri.EscapeDataString(id)}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConnectionDto> CreateConnectionAsync(CreateConnectionRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("connections", request, ApiJsonWriteOptions, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var created = await response.Content.ReadFromJsonAsync<ConnectionDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return created ?? throw new InvalidOperationException("Server returned no connection body.");
    }

    public async Task<ConnectionDto> UpdateConnectionAsync(string id, UpdateConnectionRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PatchAsJsonAsync(
            $"connections/{Uri.EscapeDataString(id)}",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var updated = await response.Content.ReadFromJsonAsync<ConnectionDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return updated ?? throw new InvalidOperationException("Server returned no connection body.");
    }

    public async Task RetireConnectionAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync(
            $"connections/{Uri.EscapeDataString(id)}",
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConnectionToolsDto?> GetConnectionToolsAsync(string id, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<ConnectionToolsDto>(
            $"connections/{Uri.EscapeDataString(id)}/tools",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public Task<SqlStructureResponseDto<SqlSchemaDto>> ListSqlSchemasAsync(string connectionId, CancellationToken cancellationToken = default) =>
        PostStructureAsync<SqlSchemaDto>(connectionId, "schemas", new SqlSchemasRequestDto(), cancellationToken);

    public Task<SqlStructureResponseDto<SqlTableDto>> ListSqlTablesAsync(string connectionId, string schema, CancellationToken cancellationToken = default) =>
        PostStructureAsync<SqlTableDto>(connectionId, "tables", new SqlTablesRequestDto(schema), cancellationToken);

    public Task<SqlStructureResponseDto<SqlColumnDto>> ListSqlColumnsAsync(string connectionId, string schema, string table, CancellationToken cancellationToken = default) =>
        PostStructureAsync<SqlColumnDto>(connectionId, "columns", new SqlColumnsRequestDto(schema, table), cancellationToken);

    /// <summary>
    /// A structure request logs in to an external system, consumes browse capacity and is audited, so it is a POST with a typed
    /// JSON body; the operator's schema and table are body values and never part of the URL.
    /// </summary>
    private async Task<SqlStructureResponseDto<T>> PostStructureAsync<T>(
        string connectionId, string operation, object request, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(
            $"connections/{Uri.EscapeDataString(connectionId)}/tools/sql-structure/{operation}",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<SqlStructureResponseDto<T>>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Server returned no structure body.");
    }

    public async Task<ConnectionDto> TestConnectionAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync(
            $"connections/{Uri.EscapeDataString(id)}/test-connect",
            content: null,
            cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var result = await response.Content.ReadFromJsonAsync<ConnectionDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Server returned no connection body.");
    }

    public async Task<IReadOnlyList<ConnectorDefinitionCatalogDto>> GetConnectorDefinitionsAsync(CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<ConnectorDefinitionCatalogDto[]>(
            "connector-definitions",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<ConnectorDefinitionCatalogDto>();
    }

    public async Task<ConnectorDefinitionCatalogDto?> GetConnectorDefinitionAsync(string id, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<ConnectorDefinitionCatalogDto>(
            $"connector-definitions/{Uri.EscapeDataString(id)}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<IntegrationDto>> GetIntegrationsAsync(string? contextId = null, string? moduleId = null, CancellationToken cancellationToken = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(contextId))
            query.Add($"contextId={Uri.EscapeDataString(contextId)}");
        if (!string.IsNullOrWhiteSpace(moduleId))
            query.Add($"moduleId={Uri.EscapeDataString(moduleId)}");
        var path = query.Count == 0 ? "integrations" : $"integrations?{string.Join("&", query)}";
        var list = await _http.GetFromJsonAsync<IntegrationDto[]>(path, ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<IntegrationDto>();
    }

    public async Task<IReadOnlyList<IntegrationFleetRowDto>> GetIntegrationFleetAsync(
        IntegrationFleetQueryParams? query = null,
        CancellationToken cancellationToken = default)
    {
        var path = BuildIntegrationFleetPath(query);
        var list = await _http.GetFromJsonAsync<IntegrationFleetRowDto[]>(path, ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<IntegrationFleetRowDto>();
    }

    private static string BuildIntegrationFleetPath(IntegrationFleetQueryParams? q)
    {
        if (q is null)
            return "integrations/fleet";
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(q.State))
            parts.Add($"state={Uri.EscapeDataString(q.State)}");
        if (q.Runnable is not null)
            parts.Add($"runnable={(q.Runnable.Value ? "true" : "false")}");
        if (q.HasBlocking is not null)
            parts.Add($"hasBlocking={(q.HasBlocking.Value ? "true" : "false")}");
        if (q.HasAdvisory is not null)
            parts.Add($"hasAdvisory={(q.HasAdvisory.Value ? "true" : "false")}");
        if (q.VerificationConcern is not null)
            parts.Add($"verificationConcern={(q.VerificationConcern.Value ? "true" : "false")}");
        if (!string.IsNullOrWhiteSpace(q.Verification))
            parts.Add($"verification={Uri.EscapeDataString(q.Verification)}");
        if (q.HasOperationalFailure is not null)
            parts.Add($"hasOperationalFailure={(q.HasOperationalFailure.Value ? "true" : "false")}");
        if (q.HasUnexpectedSilence is not null)
            parts.Add($"hasUnexpectedSilence={(q.HasUnexpectedSilence.Value ? "true" : "false")}");
        if (!string.IsNullOrWhiteSpace(q.Attention))
            parts.Add($"attention={Uri.EscapeDataString(q.Attention)}");
        if (!string.IsNullOrWhiteSpace(q.Sort))
            parts.Add($"sort={Uri.EscapeDataString(q.Sort)}");
        if (!string.IsNullOrWhiteSpace(q.Context))
            parts.Add($"contextId={Uri.EscapeDataString(q.Context)}");
        return parts.Count == 0 ? "integrations/fleet" : $"integrations/fleet?{string.Join("&", parts)}";
    }

    public async Task<IntegrationDto?> GetIntegrationAsync(string id, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<IntegrationDto>(
            $"integrations/{Uri.EscapeDataString(id)}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationScheduleDiagnosticsDto?> GetIntegrationScheduleDiagnosticsAsync(
        string integrationId,
        CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<IntegrationScheduleDiagnosticsDto>(
            $"integrations/{Uri.EscapeDataString(integrationId)}/schedule-diagnostics",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }


    public async Task<AttentionRoutingEffectiveDto?> GetIntegrationAttentionRoutingAsync(
        string integrationId,
        string? conditionKey = null,
        CancellationToken cancellationToken = default)
    {
        var q = string.IsNullOrWhiteSpace(conditionKey)
            ? ""
            : $"?conditionKey={Uri.EscapeDataString(conditionKey)}";
        return await _http.GetFromJsonAsync<AttentionRoutingEffectiveDto>(
            $"integrations/{Uri.EscapeDataString(integrationId)}/attention-routing{q}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task PutIntegrationAttentionRoutingAsync(
        string integrationId,
        UpsertAttentionRoutingRequest body,
        string? conditionKey = null,
        CancellationToken cancellationToken = default)
    {
        var q = string.IsNullOrWhiteSpace(conditionKey)
            ? ""
            : $"?conditionKey={Uri.EscapeDataString(conditionKey)}";
        var response = await _http
            .PutAsJsonAsync(
                $"integrations/{Uri.EscapeDataString(integrationId)}/attention-routing{q}",
                body,
                cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>
    /// CTX-3B: clears an integration-level attention routing override for one condition, reverting to the
    /// instance default.
    /// </summary>
    public async Task ClearIntegrationAttentionRoutingAsync(
        string integrationId,
        string? conditionKey = null,
        CancellationToken cancellationToken = default)
    {
        var q = string.IsNullOrWhiteSpace(conditionKey)
            ? ""
            : $"?conditionKey={Uri.EscapeDataString(conditionKey)}";
        var response = await _http
            .DeleteAsync(
                $"integrations/{Uri.EscapeDataString(integrationId)}/attention-routing{q}",
                cancellationToken)
            .ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AttentionRoutingEffectiveDto?> GetAttentionRoutingDefaultsAsync(
        string? conditionKey = null,
        CancellationToken cancellationToken = default)
    {
        var q = string.IsNullOrWhiteSpace(conditionKey)
            ? ""
            : $"?conditionKey={Uri.EscapeDataString(conditionKey)}";
        return await _http.GetFromJsonAsync<AttentionRoutingEffectiveDto>(
            $"attention-routing/defaults{q}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task PutAttentionRoutingDefaultsAsync(
        UpsertAttentionRoutingRequest body,
        string? conditionKey = null,
        CancellationToken cancellationToken = default)
    {
        var q = string.IsNullOrWhiteSpace(conditionKey)
            ? ""
            : $"?conditionKey={Uri.EscapeDataString(conditionKey)}";
        var response = await _http
            .PutAsJsonAsync($"attention-routing/defaults{q}", body, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AttentionContactGroupSummaryDto>> ListAttentionContactGroupsAsync(
        bool includeDisabled = false,
        CancellationToken cancellationToken = default)
    {
        var q = includeDisabled ? "?includeDisabled=true" : "";
        var rows = await _http.GetFromJsonAsync<List<AttentionContactGroupSummaryDto>>(
            $"attention-contact-groups{q}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return rows ?? new List<AttentionContactGroupSummaryDto>();
    }

    /// <inheritdoc />
    public async Task<AttentionContactGroupDetailDto?> GetAttentionContactGroupAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<AttentionContactGroupDetailDto>(
            $"attention-contact-groups/{Uri.EscapeDataString(id)}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AttentionContactGroupDetailDto> CreateAttentionContactGroupAsync(
        CreateAttentionContactGroupRequest body,
        CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PostAsJsonAsync("attention-contact-groups", body, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AttentionContactGroupDetailDto>(
                ApiJsonReadOptions,
                cancellationToken).ConfigureAwait(false))!;
    }

    /// <inheritdoc />
    public async Task<AttentionContactGroupDetailDto?> UpdateAttentionContactGroupAsync(
        string id,
        UpdateAttentionContactGroupRequest body,
        CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PutAsJsonAsync($"attention-contact-groups/{Uri.EscapeDataString(id)}", body, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AttentionContactGroupDetailDto>(
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AttentionContactGroupDetailDto?> ReplaceAttentionContactGroupMembersAsync(
        string id,
        ReplaceAttentionContactGroupMembersRequest body,
        CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PutAsJsonAsync(
                $"attention-contact-groups/{Uri.EscapeDataString(id)}/members",
                body,
                cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AttentionContactGroupDetailDto>(
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OperationalTeamSummaryDto>> ListOperationalTeamsAsync(
        bool includeDisabled = false,
        CancellationToken cancellationToken = default)
    {
        var q = includeDisabled ? "?includeDisabled=true" : "";
        var rows = await _http.GetFromJsonAsync<List<OperationalTeamSummaryDto>>(
            $"operational-teams{q}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return rows ?? new List<OperationalTeamSummaryDto>();
    }

    /// <inheritdoc />
    public async Task<OperationalTeamDetailDto?> GetOperationalTeamAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<OperationalTeamDetailDto>(
            $"operational-teams/{Uri.EscapeDataString(id)}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OperationalTeamDetailDto> CreateOperationalTeamAsync(
        CreateOperationalTeamRequest body,
        CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PostAsJsonAsync("operational-teams", body, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<OperationalTeamDetailDto>(
                ApiJsonReadOptions,
                cancellationToken).ConfigureAwait(false))!;
    }

    /// <inheritdoc />
    public async Task<OperationalTeamDetailDto?> UpdateOperationalTeamAsync(
        string id,
        UpdateOperationalTeamRequest body,
        CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PutAsJsonAsync($"operational-teams/{Uri.EscapeDataString(id)}", body, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OperationalTeamDetailDto>(
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OperationalTeamDetailDto?> ReplaceOperationalTeamMembersAsync(
        string id,
        ReplaceOperationalTeamMembersRequest body,
        CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PutAsJsonAsync($"operational-teams/{Uri.EscapeDataString(id)}/members", body, cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<OperationalTeamDetailDto>(
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<bool> AcknowledgeIntegrationAttentionIncidentAsync(
        string integrationId,
        string incidentId,
        string? note,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
                $"integrations/{Uri.EscapeDataString(integrationId)}/attention-incidents/{Uri.EscapeDataString(incidentId)}/acknowledge",
                new AcknowledgeAttentionIncidentRequest(note),
                cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;
        // The server's message and status reach the caller: a 409 says the incident is resolved, a 403 that the permission is missing.
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return true;
    }

    public async Task<IntegrationOperatorDetailDto?> GetIntegrationOperatorDetailAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"integrations/{Uri.EscapeDataString(id)}/detail",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<IntegrationOperatorDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationConfigurationDeclarationsDto?> GetIntegrationConfigurationDeclarationsAsync(
        string integrationId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/configuration/declarations",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<IntegrationConfigurationDeclarationsDto>(
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationReadinessDto?> GetIntegrationReadinessAsync(
        string integrationId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/readiness",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<IntegrationReadinessDto>(
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationProcedureReadinessDto?> GetIntegrationProcedureReadinessAsync(
        string integrationId,
        string procedureId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/procedures/{Uri.EscapeDataString(procedureId)}/readiness",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<IntegrationProcedureReadinessDto>(
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationProcedureListDto?> GetIntegrationProceduresAsync(string integrationId, CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/procedures",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<IntegrationProcedureListDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationProcedureDetailDto?> GetIntegrationProcedureAsync(
        string integrationId,
        string procedureId,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/procedures/{Uri.EscapeDataString(procedureId)}",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<IntegrationProcedureDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationProcedureLaunchClientResult> LaunchIntegrationProcedureAsync(
        string integrationId,
        string procedureId,
        IReadOnlyDictionary<string, object?>? parameters,
        string? idempotencyKey,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/procedures/{Uri.EscapeDataString(procedureId)}/launch",
            new { parameters, idempotencyKey, correlationId },
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);

        var status = (int)response.StatusCode;
        if (response.StatusCode == HttpStatusCode.Accepted)
        {
            var dto = await response.Content.ReadFromJsonAsync<IntegrationProcedureLaunchResultDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
            return new IntegrationProcedureLaunchClientResult(true, dto, status, null, null);
        }

        var (code, message) = await TryReadProcedureErrorBodyAsync(response, cancellationToken).ConfigureAwait(false);
        return new IntegrationProcedureLaunchClientResult(false, null, status, code, message ?? response.ReasonPhrase);
    }

    private static async Task<(string? Code, string? Error)> TryReadProcedureErrorBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;
            string? code = root.TryGetProperty("code", out var c) ? c.GetString() : null;
            string? error = root.TryGetProperty("error", out var e) ? e.GetString() : null;
            return (code, error);
        }
        catch
        {
            return (null, null);
        }
    }

    public async Task<IntegrationDto> CreateIntegrationAsync(CreateIntegrationRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("integrations", request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<IntegrationDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Unexpected null response from CreateIntegration.");
    }

    public async Task<IntegrationDto> UpdateIntegrationAsync(string id, UpdateIntegrationRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PatchAsJsonAsync($"integrations/{Uri.EscapeDataString(id)}", request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<IntegrationDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Unexpected null response from UpdateIntegration.");
    }

    public async Task DeleteIntegrationAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync($"integrations/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IntegrationDto> ActivateIntegrationAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"integrations/{Uri.EscapeDataString(id)}/activate", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var result = await response.Content.ReadFromJsonAsync<IntegrationDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Unexpected null response from ActivateIntegration.");
    }

    public async Task<IntegrationDto> DeactivateIntegrationAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"integrations/{Uri.EscapeDataString(id)}/deactivate", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var result = await response.Content.ReadFromJsonAsync<IntegrationDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Unexpected null response from DeactivateIntegration.");
    }

    public async Task<IntegrationDto> RetireIntegrationAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"integrations/{Uri.EscapeDataString(id)}/retire", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        var result = await response.Content.ReadFromJsonAsync<IntegrationDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Unexpected null response from RetireIntegration.");
    }

    public async Task<IReadOnlyList<IntegrationBindingDto>> GetIntegrationBindingsAsync(string integrationId, CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<IntegrationBindingDto[]>(
            $"integrations/{Uri.EscapeDataString(integrationId)}/bindings",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<IntegrationBindingDto>();
    }

    public async Task<IntegrationBindingDto> CreateIntegrationBindingAsync(string integrationId, CreateIntegrationBindingRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/bindings",
            request,
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<IntegrationBindingDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Unexpected null response from CreateIntegrationBinding.");
    }

    public async Task DeleteIntegrationBindingAsync(string integrationId, string bindingId, CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/bindings/{Uri.EscapeDataString(bindingId)}",
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<EligibleConnectionDto>> GetIntegrationEligibleConnectionsAsync(string integrationId, string slotName, string contractType, CancellationToken cancellationToken = default)
    {
        var query = $"?slotName={Uri.EscapeDataString(slotName)}&contractType={Uri.EscapeDataString(contractType)}";
        var list = await _http.GetFromJsonAsync<EligibleConnectionDto[]>(
            $"integrations/{Uri.EscapeDataString(integrationId)}/bindings/eligible-connections{query}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<EligibleConnectionDto>();
    }

    public async Task<IReadOnlyList<ModuleSlotDto>> GetIntegrationModuleSlotsAsync(string integrationId, CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<ModuleSlotDto[]>(
            $"integrations/{Uri.EscapeDataString(integrationId)}/bindings/slots",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<ModuleSlotDto>();
    }

    public async Task<IReadOnlyList<ScheduleDto>> GetIntegrationSchedulesAsync(string integrationId, CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<ScheduleDto[]>(
            $"integrations/{Uri.EscapeDataString(integrationId)}/schedules",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<ScheduleDto>();
    }

    public async Task<ScheduleDto> CreateIntegrationScheduleAsync(string integrationId, CreateIntegrationScheduleRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/schedules",
            request,
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        await EnsureScheduleSavedAsync(response, cancellationToken).ConfigureAwait(false);
        var result = await response.Content.ReadFromJsonAsync<ScheduleDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? throw new InvalidOperationException("Unexpected null response from CreateIntegrationSchedule.");
    }

    public async Task<IReadOnlyList<ScheduleDto>> GetSchedulesAsync(string? contextId = null, CancellationToken cancellationToken = default)
    {
        var path = string.IsNullOrWhiteSpace(contextId) ? "schedules" : $"schedules?contextId={Uri.EscapeDataString(contextId)}";
        var list = await _http.GetFromJsonAsync<ScheduleDto[]>(path, cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<ScheduleDto>();
    }

    public async Task<ScheduleDetailDto?> GetScheduleAsync(string id, string? runtimePlaneId = "local", CancellationToken cancellationToken = default)
    {
        var query = string.IsNullOrEmpty(runtimePlaneId) ? "" : $"?runtimePlaneId={Uri.EscapeDataString(runtimePlaneId)}";
        return await _http.GetFromJsonAsync<ScheduleDetailDto>(
            $"schedules/{Uri.EscapeDataString(id)}{query}",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task EnableScheduleAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"schedules/{Uri.EscapeDataString(id)}/enable", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task DisableScheduleAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync($"schedules/{Uri.EscapeDataString(id)}/disable", content: null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteScheduleAsync(string id, CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync($"schedules/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ScheduleDto> CreateScheduleAsync(CreateScheduleRequest request, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            request.Name,
            request.RecurrenceExpression,
            TimeZone = request.TimeZone ?? "UTC",
            request.Enabled,
            TargetJobType = request.TargetJobType ?? 0,
            request.TargetJobConfiguration,
            request.ExecutionPolicyRef,
            RuntimePlaneId = request.RuntimePlaneId ?? "local",
            request.IntegrationId,
            request.ProcedureId,
            request.Inputs
        };
        var response = await _http.PostAsJsonAsync("schedules", body, cancellationToken).ConfigureAwait(false);
        await EnsureScheduleSavedAsync(response, cancellationToken).ConfigureAwait(false);
        var created = await response.Content.ReadFromJsonAsync<ScheduleDto>(cancellationToken).ConfigureAwait(false);
        return created ?? throw new InvalidOperationException("Server returned no schedule body.");
    }

    public async Task<ScheduleDto> UpdateScheduleAsync(string id, UpdateScheduleRequest request, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            request.Name,
            request.RecurrenceExpression,
            request.TimeZone,
            request.Enabled,
            request.ProcedureId,
            request.Inputs
        };
        var response = await _http.PatchAsJsonAsync($"schedules/{Uri.EscapeDataString(id)}", body, cancellationToken).ConfigureAwait(false);
        await EnsureScheduleSavedAsync(response, cancellationToken).ConfigureAwait(false);
        var updated = await response.Content.ReadFromJsonAsync<ScheduleDto>(cancellationToken).ConfigureAwait(false);
        return updated ?? throw new InvalidOperationException("Server returned no schedule body.");
    }

    private static async Task EnsureScheduleSavedAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.StatusCode == HttpStatusCode.BadRequest)
            throw await ParseValidationExceptionAsync(response, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<ScheduleValidationException> ParseValidationExceptionAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        try
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            if (json.TryGetProperty("errors", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var e in arr.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String)
                        errors.Add(e.GetString() ?? "Unknown error");
            }
            else if (json.TryGetProperty("error", out var single) && single.ValueKind == JsonValueKind.String)
            {
                errors.Add(single.GetString()!);
            }
        }
        catch
        {
            errors.Add(response.ReasonPhrase ?? "Validation failed.");
        }
        if (errors.Count == 0)
            errors.Add(response.ReasonPhrase ?? "Validation failed.");
        return new ScheduleValidationException(errors);
    }

    public async Task<IReadOnlyList<BlockedWorkRemediationEntryDto>> GetBlockedWorkAsync(
        string? runtimePlaneId = "local",
        int windowHours = 24,
        CancellationToken cancellationToken = default)
    {
        var query = $"?runtimePlaneId={Uri.EscapeDataString(runtimePlaneId ?? "local")}&windowHours={windowHours}";
        var list = await _http.GetFromJsonAsync<BlockedWorkRemediationEntryDto[]>(
            $"control/recovery/blocked-work{query}",
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<BlockedWorkRemediationEntryDto>();
    }

    public async Task<BlockedWorkRemediationEntryDto?> GetBlockedWorkItemAsync(string runId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<BlockedWorkRemediationEntryDto>(
            $"control/recovery/blocked-work/{Uri.EscapeDataString(runId)}",
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<BlockedWorkRetryResult> RetryBlockedWorkAsync(string runId, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync(
            $"control/recovery/blocked-work/{Uri.EscapeDataString(runId)}/retry",
            content: null,
            cancellationToken).ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            var newRunId = json.TryGetProperty("runId", out var r) ? r.GetString() : null;
            return new BlockedWorkRetryResult(true, newRunId, null, false);
        }

        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            var inspectionOnly = json.TryGetProperty("inspectionOnly", out var io) && io.GetBoolean();
            var error = json.TryGetProperty("message", out var m) ? m.GetString() : json.TryGetProperty("error", out var e) ? e.GetString() : response.ReasonPhrase;
            return new BlockedWorkRetryResult(false, null, error, inspectionOnly);
        }

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            var error = json.TryGetProperty("error", out var e) ? e.GetString() : response.ReasonPhrase;
            return new BlockedWorkRetryResult(false, null, error ?? "Conflict", false);
        }

        response.EnsureSuccessStatusCode();
        return new BlockedWorkRetryResult(false, null, response.ReasonPhrase, false);
    }

    public async Task<SchedulerManualOperationResultDto?> TriggerSchedulerRunCycleAsync(string? runtimePlaneId = "local", CancellationToken cancellationToken = default)
    {
        var query = $"?runtimePlaneId={Uri.EscapeDataString(runtimePlaneId ?? "local")}";
        using var response = await _http.PostAsync($"control/scheduler/run-cycle{query}", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<SchedulerManualOperationResultDto>(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<SchedulerManualOperationResultDto?> RecoverStaleScheduleRunsAsync(string? runtimePlaneId = "local", CancellationToken cancellationToken = default)
    {
        var query = $"?runtimePlaneId={Uri.EscapeDataString(runtimePlaneId ?? "local")}";
        using var response = await _http.PostAsync($"control/scheduler/recover-stale{query}", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<SchedulerManualOperationResultDto>(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // --- ResourceContexts (CTX-3A Plan 3, wraps ResourceContextsController) ---

    public async Task<IReadOnlyList<ResourceContextDto>> GetResourceContextsAsync(bool includeArchived = false, CancellationToken cancellationToken = default)
    {
        var path = includeArchived ? "resource-contexts?includeArchived=true" : "resource-contexts";
        var result = await _http.GetFromJsonAsync<ResourceContextDto[]>(path, ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? [];
    }

    public async Task<ResourceContextDto?> GetResourceContextAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"resource-contexts/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<ResourceContextDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ResourceContextDto> CreateResourceContextAsync(CreateResourceContextRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("resource-contexts", request, ApiJsonWriteOptions, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<ResourceContextDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<ResourceContextDto> UpdateResourceContextAsync(string id, UpdateResourceContextRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PatchAsJsonAsync($"resource-contexts/{Uri.EscapeDataString(id)}", request, ApiJsonWriteOptions, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<ResourceContextDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Archives a ResourceContext. The server (ResourceContextsController.Archive) returns 409 with two
    /// distinct body shapes depending on cause -- see <see cref="ResourceContextArchiveConflictException"/>.
    /// We must not assume every 409 body is a <see cref="ResourceContextOwnershipSummaryDto"/>: a plain
    /// <c>{ error }</c> body would deserialize into that record just fine with every field null, silently
    /// masquerading as "context owns nothing," so shape detection here keys off which JSON properties are
    /// actually present, not off whether deserialization throws.
    /// </summary>
    public async Task<ResourceContextDto> ArchiveResourceContextAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync($"resource-contexts/{Uri.EscapeDataString(id)}/archive", content: null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict)
            throw await BuildArchiveConflictExceptionAsync(response, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<ResourceContextDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<ResourceContextDto> UnarchiveResourceContextAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync($"resource-contexts/{Uri.EscapeDataString(id)}/unarchive", content: null, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<ResourceContextDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Omit-not-zero: the server dictionary never includes a key for a ResourceContext owning nothing,
    /// so this method returns exactly what the server sent (no zero-filling) -- callers must treat a
    /// missing key as "no resources," not as an error or as zero. See the interface doc for detail.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, ResourceContextOwnershipSummaryDto>> GetResourceContextSummaryAsync(CancellationToken cancellationToken = default)
    {
        var result = await _http.GetFromJsonAsync<Dictionary<string, ResourceContextOwnershipSummaryDto>>(
            "resource-contexts/summary", ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return result ?? new Dictionary<string, ResourceContextOwnershipSummaryDto>();
    }

    public async Task<ResourceContextResourcesResult> GetResourceContextResourcesAsync(
        string resourceContextId,
        string? type = null,
        string? q = null,
        CancellationToken cancellationToken = default)
    {
        var pairs = new List<string>();
        Add(pairs, "type", type);
        Add(pairs, "q", q);
        var query = pairs.Count == 0 ? "" : "?" + string.Join("&", pairs);
        var result = await _http.GetFromJsonAsync<ResourceContextResourcesResult>(
            $"resource-contexts/{Uri.EscapeDataString(resourceContextId)}/resources{query}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return result ?? new ResourceContextResourcesResult([], 0);
    }

    private static readonly string[] OwnershipSummaryFieldNames =
    [
        "liveIntegrations", "retiredIntegrations", "activeConnections",
        "retiredConnections", "enabledSchedules", "disabledSchedules"
    ];

    private static async Task<ResourceContextArchiveConflictException> BuildArchiveConflictExceptionAsync(
        HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string raw;
        try
        {
            raw = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return new ResourceContextArchiveConflictException(
                ResourceContextArchiveConflictReason.Unrecognized,
                "The ResourceContext could not be archived (409 Conflict).",
                null);
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                var looksLikeOwnershipSummary = OwnershipSummaryFieldNames.Any(name => TryGetPropertyIgnoreCase(root, name, out _));
                if (looksLikeOwnershipSummary)
                {
                    var summary = JsonSerializer.Deserialize<ResourceContextOwnershipSummaryDto>(raw, ApiJsonReadOptions);
                    if (summary is not null)
                    {
                        return new ResourceContextArchiveConflictException(
                            ResourceContextArchiveConflictReason.OwnershipBlocked,
                            "The ResourceContext still owns one or more live resources and cannot be archived.",
                            summary);
                    }
                }

                if (TryGetPropertyIgnoreCase(root, "error", out var errorEl) && errorEl.ValueKind == JsonValueKind.String)
                {
                    var message = errorEl.GetString();
                    return new ResourceContextArchiveConflictException(
                        ResourceContextArchiveConflictReason.Reserved,
                        string.IsNullOrWhiteSpace(message) ? "The ResourceContext cannot be archived." : message,
                        null);
                }
            }
        }
        catch (JsonException)
        {
            // Fall through to the raw-message fallback below.
        }

        var fallbackMessage = ParseManagementApiErrorPayload(raw);
        return new ResourceContextArchiveConflictException(
            ResourceContextArchiveConflictReason.Unrecognized,
            string.IsNullOrWhiteSpace(fallbackMessage) ? "The ResourceContext could not be archived (409 Conflict)." : fallbackMessage,
            null);
    }

    public Task<ResourceMovePreviewDto> GetIntegrationOwnershipMovePreviewAsync(string integrationId, string targetResourceContextId, CancellationToken cancellationToken = default) =>
        GetMovePreviewAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/ownership/move-preview?targetResourceContextId={Uri.EscapeDataString(targetResourceContextId)}",
            cancellationToken);

    public Task<ResourceMovePreviewDto> MoveIntegrationOwnershipAsync(string integrationId, string targetResourceContextId, CancellationToken cancellationToken = default) =>
        SendMoveAsync($"integrations/{Uri.EscapeDataString(integrationId)}/ownership/move", targetResourceContextId, cancellationToken);

    public Task<ResourceMovePreviewDto> GetConnectionOwnershipMovePreviewAsync(string connectionId, string targetResourceContextId, CancellationToken cancellationToken = default) =>
        GetMovePreviewAsync(
            $"connections/{Uri.EscapeDataString(connectionId)}/ownership/move-preview?targetResourceContextId={Uri.EscapeDataString(targetResourceContextId)}",
            cancellationToken);

    public Task<ResourceMovePreviewDto> MoveConnectionOwnershipAsync(string connectionId, string targetResourceContextId, CancellationToken cancellationToken = default) =>
        SendMoveAsync($"connections/{Uri.EscapeDataString(connectionId)}/ownership/move", targetResourceContextId, cancellationToken);

    public Task<ResourceMovePreviewDto> GetScheduleOwnershipMovePreviewAsync(string scheduleId, string targetResourceContextId, CancellationToken cancellationToken = default) =>
        GetMovePreviewAsync(
            $"schedules/{Uri.EscapeDataString(scheduleId)}/ownership/move-preview?targetResourceContextId={Uri.EscapeDataString(targetResourceContextId)}",
            cancellationToken);

    public Task<ResourceMovePreviewDto> MoveScheduleOwnershipAsync(string scheduleId, string targetResourceContextId, CancellationToken cancellationToken = default) =>
        SendMoveAsync($"schedules/{Uri.EscapeDataString(scheduleId)}/ownership/move", targetResourceContextId, cancellationToken);

    /// <summary>
    /// Ownership move preview is a plain GET; every non-success status (including 403/404) routes through
    /// the house <see cref="EnsureSuccessOrThrowAsync"/> convention -- the preview endpoint never itself
    /// returns 409 (only the move POST distinguishes the two 409 shapes).
    /// </summary>
    private async Task<ResourceMovePreviewDto> GetMovePreviewAsync(string route, CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(route, cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<ResourceMovePreviewDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// CTX-3B design gate §8.2/§8.3: a move POST can answer with five distinct shapes, and only two of
    /// them are exceptional:
    ///   200                                    -> moved; return the preview (CanMove == true).
    ///   409 with a full preview body            -> blocked by a family-specific blocker; a normal,
    ///                                              renderable outcome (CanMove == false) -- NOT thrown.
    ///   409 with { error, code }                -> the ownership mutation gate timed out (transient);
    ///                                              throw OwnershipMoveBusyException (an InvalidOperationException)
    ///                                              with the server's message when code is the busy code, else a
    ///                                              plain InvalidOperationException.
    ///   400 with { error }                      -> a common blocker (unknown/archived/same target);
    ///                                              throw InvalidOperationException with the server's message.
    ///   anything else (403, 404, 500, ...)      -> EnsureSuccessOrThrowAsync (house convention; never a
    ///                                              bare EnsureSuccessStatusCode(), which is exactly the
    ///                                              CTX-3A regression this task exists to avoid).
    /// The two 409 shapes are told apart by presence of the "code" property (or absence of "resourceType"),
    /// not by Content-Type, matching BuildArchiveConflictExceptionAsync's precedent above.
    /// </summary>
    private async Task<ResourceMovePreviewDto> SendMoveAsync(string route, string targetResourceContextId, CancellationToken cancellationToken)
    {
        using var response = await _http.PostAsJsonAsync(
            route, new ResourceOwnershipMoveRequest(targetResourceContextId), ApiJsonWriteOptions, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            // Two distinct 409s: a blocked move (full preview body, a normal renderable outcome) and a
            // transient ownership-gate timeout ({ error, code }). Only the latter is exceptional.
            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (TryReadMoveBlockedPreview(payload, out var blocked))
                return blocked;
            var message = ParseManagementApiErrorPayload(payload) ?? "Another ownership change is in progress. Wait a moment and try again.";
            if (IsOwnershipBusyPayload(payload))
                throw new OwnershipMoveBusyException(message);
            throw new InvalidOperationException(message);
        }

        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(ParseManagementApiErrorPayload(payload) ?? "The move request was rejected.");
        }

        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false); // house convention; never bare EnsureSuccessStatusCode
        return (await response.Content.ReadFromJsonAsync<ResourceMovePreviewDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// True when a non-preview move 409 body carries the transient ownership-busy machine code
    /// (<see cref="ResourceMoveErrorCodes.OwnershipOperationBusy"/>). Any other or unparseable body is false.
    /// </summary>
    private static bool IsOwnershipBusyPayload(string raw)
    {
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && TryGetPropertyIgnoreCase(root, "code", out var codeEl)
                && codeEl.ValueKind == JsonValueKind.String
                && string.Equals(codeEl.GetString(), ResourceMoveErrorCodes.OwnershipOperationBusy, StringComparison.Ordinal);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// Distinguishes the move endpoint's two 409 bodies by JSON shape: the full preview always carries
    /// "resourceType"; the transient busy-gate error never does (it is only "error"/"code"). Checking
    /// property presence -- not whether deserialization throws -- avoids a plain "{ error, code }" body
    /// silently masquerading as a preview with every field null/default, mirroring
    /// BuildArchiveConflictExceptionAsync's shape-detection idiom above.
    /// </summary>
    private static bool TryReadMoveBlockedPreview(string raw, out ResourceMovePreviewDto preview)
    {
        preview = null!;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;

            if (TryGetPropertyIgnoreCase(root, "code", out _))
                return false; // busy-gate shape: { error, code }

            if (!TryGetPropertyIgnoreCase(root, "resourceType", out _))
                return false; // not a preview shape at all

            var deserialized = JsonSerializer.Deserialize<ResourceMovePreviewDto>(raw, ApiJsonReadOptions);
            if (deserialized is null)
                return false;

            preview = deserialized;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task<GovernanceDescriptorResponse> GetGovernanceDescriptorsAsync(CancellationToken cancellationToken = default)
    {
        var dto = await _http.GetFromJsonAsync<GovernanceDescriptorResponse>("governance/descriptors", cancellationToken).ConfigureAwait(false);
        return dto ?? new GovernanceDescriptorResponse([], []);
    }

    public async Task<IReadOnlyList<RoleDto>> GetRolesAsync(CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<RoleDto[]>("roles", cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<RoleDto>();
    }

    public async Task<RoleDetailDto?> GetRoleAsync(string roleId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<RoleDetailDto>($"roles/{Uri.EscapeDataString(roleId)}", cancellationToken).ConfigureAwait(false);
    }

    public async Task SetRolePermissionsAsync(string roleId, SetRolePermissionsRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PutAsJsonAsync($"roles/{Uri.EscapeDataString(roleId)}/permissions", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Conflict)
            throw await ReadRoleLifecycleConflictAsync(response, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.NotFound)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(msg ?? "Request failed.");
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to assign permissions.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
    }

    public async Task<RoleDetailDto> CreateRoleAsync(CreateRoleRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("roles", request, ApiJsonWriteOptions, cancellationToken).ConfigureAwait(false);
        await ThrowIfRoleLifecycleFailedAsync(response, "Not authorized to manage roles.", cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<RoleDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return body ?? throw new InvalidOperationException("Create role succeeded without a role.");
    }

    public async Task<RoleDetailDto> UpdateRoleMetadataAsync(string roleId, UpdateRoleMetadataRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PatchAsJsonAsync(
            $"roles/{Uri.EscapeDataString(roleId)}",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        await ThrowIfRoleLifecycleFailedAsync(response, "Not authorized to manage roles.", cancellationToken).ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<RoleDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return body ?? throw new InvalidOperationException("Update role succeeded without a role.");
    }

    public async Task DeleteRoleAsync(string roleId, CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync($"roles/{Uri.EscapeDataString(roleId)}", cancellationToken).ConfigureAwait(false);
        await ThrowIfRoleLifecycleFailedAsync(response, "Not authorized to manage roles.", cancellationToken).ConfigureAwait(false);
    }

    public async Task<RoleAssignmentsDto?> GetRoleAssignmentsAsync(string roleId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"roles/{Uri.EscapeDataString(roleId)}/assignments", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to read role assignments.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RoleAssignmentsDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    private async Task ThrowIfRoleLifecycleFailedAsync(HttpResponseMessage response, string forbiddenMessage, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;
        if (response.StatusCode == HttpStatusCode.Conflict)
            throw await ReadRoleLifecycleConflictAsync(response, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.NotFound)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(msg ?? "Request failed.");
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException(forbiddenMessage, null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
    }

    private static async Task<RoleLifecycleConflictException> ReadRoleLifecycleConflictAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var code = "conflict";
        string? message = null;
        int? assignmentCount = null;
        try
        {
            var raw = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (TryGetPropertyIgnoreCase(root, "error", out var error) && error.ValueKind == JsonValueKind.String)
                    code = string.IsNullOrWhiteSpace(error.GetString()) ? code : error.GetString()!;
                if (TryGetPropertyIgnoreCase(root, "message", out var msg) && msg.ValueKind == JsonValueKind.String)
                    message = msg.GetString();
                if (TryGetPropertyIgnoreCase(root, "assignmentCount", out var count)
                    && count.ValueKind == JsonValueKind.Number
                    && count.TryGetInt32(out var n))
                    assignmentCount = n;
            }
        }
        catch (JsonException)
        {
            /* fall through */
        }

        return new RoleLifecycleConflictException(code, message ?? "The role could not be changed.", assignmentCount);
    }

    public async Task<UserListResponse> GetUserPageAsync(int skip, int take, CancellationToken cancellationToken = default, string? query = null)
    {
        var queryString = $"?skip={skip}&take={take}";
        if (!string.IsNullOrWhiteSpace(query))
            queryString += $"&q={Uri.EscapeDataString(query)}";
        var dto = await _http.GetFromJsonAsync<UserListResponse>($"users{queryString}", cancellationToken).ConfigureAwait(false);
        return dto ?? new UserListResponse([], 0);
    }

    public async Task<CreateUserResponse> CreateUserAsync(CreateUserRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("users", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.Conflict)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(msg ?? "Could not create user.");
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to create users.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CreateUserResponse>(cancellationToken).ConfigureAwait(false);
        return body ?? throw new InvalidOperationException("Create user succeeded without a user id.");
    }

    public async Task<RenameUsernameResponse> RenameUserAsync(string userId, string username, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"users/{Uri.EscapeDataString(userId)}/username",
            new { username },
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadFromJsonAsync<RenameUsernameResponse>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
            return body ?? throw new InvalidOperationException("Rename succeeded without a result.");
        }

        IdentityLinkErrorResponse? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<IdentityLinkErrorResponse>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // No structured body (a malformed one, or a gateway page that is not JSON): fall back to a plain message for the status.
        }

        // A 5xx or 408 does not prove the rename was refused (the change may have committed before the error), so whatever
        // the body says, the operator is told the outcome is unknown rather than that it failed.
        var message = UsernameRenameException.IsOutcomeUnknown(response.StatusCode)
            ? "The server could not complete the request. " + UsernameRenameException.ConfirmByRefreshing
            : !string.IsNullOrWhiteSpace(error?.Message)
                ? error!.Message
                : response.StatusCode switch
                {
                    HttpStatusCode.Forbidden => "Not authorized to manage users.",
                    HttpStatusCode.NotFound => "User not found.",
                    _ => "Could not change the username."
                };
        throw new UsernameRenameException(message, response.StatusCode, error?.Code);
    }

    public async Task<IReadOnlyList<EntraProvisioningRegistrationDto>> GetEntraProvisioningRegistrationsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("users/entra/registrations", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to manage users.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
        var list = await response.Content.ReadFromJsonAsync<EntraProvisioningRegistrationDto[]>(cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<EntraProvisioningRegistrationDto>();
    }

    public async Task<EntraProvisioningDirectoryPageDto> SearchEntraProvisioningDirectoryAsync(
        string registrationId,
        string? search = null,
        string? continuation = null,
        int top = 25,
        CancellationToken cancellationToken = default)
    {
        var qs = $"?registrationId={Uri.EscapeDataString(registrationId)}&top={top}";
        if (!string.IsNullOrWhiteSpace(search))
            qs += $"&search={Uri.EscapeDataString(search.Trim())}";
        if (!string.IsNullOrWhiteSpace(continuation))
            qs += $"&continuation={Uri.EscapeDataString(continuation)}";
        using var response = await _http.GetAsync("users/entra/directory" + qs, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to manage users.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EntraProvisioningDirectoryPageDto>(cancellationToken).ConfigureAwait(false)
            ?? new EntraProvisioningDirectoryPageDto(false, "No directory results were returned.", null, registrationId, null, null, []);
    }

    public async Task<EntraProvisioningBatchResultDto> ProvisionFromEntraDirectoryAsync(
        EntraDirectoryProvisionRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("users/entra", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to manage users.", null, HttpStatusCode.Forbidden);
        if (!response.IsSuccessStatusCode)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<EntraProvisioningBatchResultDto>(cancellationToken).ConfigureAwait(false)
            ?? new EntraProvisioningBatchResultDto([]);
    }

    public async Task<EntraAccessRequestListDto> GetEntraAccessRequestsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("users/entra/access-requests", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to manage users.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EntraAccessRequestListDto>(cancellationToken).ConfigureAwait(false)
            ?? new EntraAccessRequestListDto(0, []);
    }

    public async Task<EntraProvisioningPersonResultDto> ApproveEntraAccessRequestAsync(
        string requestId,
        EntraAccessRequestDecisionRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"users/entra/access-requests/{Uri.EscapeDataString(requestId)}/approve",
            request,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to manage users.", null, HttpStatusCode.Forbidden);
        if (!response.IsSuccessStatusCode)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<EntraProvisioningPersonResultDto>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Approve succeeded without a result.");
    }

    public async Task RejectEntraAccessRequestAsync(string requestId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync(
            $"users/entra/access-requests/{Uri.EscapeDataString(requestId)}/reject",
            null,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to manage users.", null, HttpStatusCode.Forbidden);
        if (!response.IsSuccessStatusCode)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
    }

    public async Task<EntraAccessRequestSessionDto?> GetAccessRequestSessionAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("access-requests/session", cancellationToken).ConfigureAwait(false);
        // 401/403 are the only "no access-request session" answers. Anything else (5xx, an unexpected status) is an
        // availability failure and must reach the caller as one: reading it as "no session" made an outage look
        // like being signed out.
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EntraAccessRequestSessionDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EntraAccessRequestSessionDto> SubmitAccessRequestAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync("access-requests", null, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        return await response.Content.ReadFromJsonAsync<EntraAccessRequestSessionDto>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Access request succeeded without a session.");
    }

    public async Task SignOutAccessRequestAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync("access-requests/sign-out", null, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return;
        response.EnsureSuccessStatusCode();
    }

    public async Task<UserDetailDto?> GetUserAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<UserDetailDto>($"users/{Uri.EscapeDataString(userId)}", cancellationToken).ConfigureAwait(false);
    }

    public async Task<PrincipalEffectiveAccessDto?> GetEffectiveAccessAsync(string userId, CancellationToken cancellationToken = default)
    {
        return await _http.GetFromJsonAsync<PrincipalEffectiveAccessDto>($"users/{Uri.EscapeDataString(userId)}/effective-access", cancellationToken).ConfigureAwait(false);
    }

    public async Task AssignRoleAsync(string userId, string roleId, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"users/{Uri.EscapeDataString(userId)}/roles",
            new { roleId },
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest || response.StatusCode == HttpStatusCode.NotFound)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(msg ?? "Request failed.");
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to assign roles.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
    }

    public async Task RemoveRoleAsync(string userId, string roleId, CancellationToken cancellationToken = default)
    {
        var response = await _http.DeleteAsync(
            $"users/{Uri.EscapeDataString(userId)}/roles/{Uri.EscapeDataString(roleId)}",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException(msg ?? "User or role not found.");
        }
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to remove roles.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
    }

    public async Task AddIdentityLinkAsync(string userId, AddIdentityLinkRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"users/{Uri.EscapeDataString(userId)}/identity-links",
            request,
            cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return;

        IdentityLinkErrorResponse? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<IdentityLinkErrorResponse>(cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            /* fall through */
        }

        var message = error?.Message ?? "Could not add identity link.";
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    public async Task SetLocalCredentialDisabledAsync(string userId, bool isDisabled, CancellationToken cancellationToken = default)
    {
        var response = await _http.PatchAsJsonAsync(
            $"users/{Uri.EscapeDataString(userId)}/local-credential",
            new { isDisabled },
            cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return;

        IdentityLinkErrorResponse? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<IdentityLinkErrorResponse>(cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            /* fall through */
        }

        var message = error?.Message ?? "Could not update local sign-in.";
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    private static async Task<string?> TryGetMessageFromResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken).ConfigureAwait(false);
            if (json.TryGetProperty("message", out var prop))
                return prop.GetString();
        }
        catch { }
        return null;
    }

    public async Task<OperatorCapabilitiesDto> GetOperatorCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("control/capabilities", cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<OperatorCapabilitiesDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return dto ?? new OperatorCapabilitiesDto(false, false, false, false, false);
    }

    public async Task<StartOperationResult> StartOperationAsync(
        string operationDefinitionId,
        string integrationId,
        IReadOnlyDictionary<string, object?>? parameters,
        string? idempotencyKey,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(integrationId))
            throw new ArgumentException("IntegrationId is required for manual operation starts.", nameof(integrationId));

        var response = await _http.PostAsJsonAsync(
            $"operations/{operationDefinitionId}/start",
            new { parameters, idempotencyKey, correlationId, integrationId },
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<StartOperationResult>(cancellationToken).ConfigureAwait(false);
        return result ?? new StartOperationResult(Guid.NewGuid().ToString("N"), "unknown", operationDefinitionId, "requested");
    }

    private static string BuildRunsQuery(RunQueryFilter? filter)
    {
        if (filter is null)
            return string.Empty;

        var pairs = new List<string>();
        Add(pairs, "executionKind", filter.ExecutionKind);
        Add(pairs, "operationDefinitionId", filter.OperationDefinitionId);
        Add(pairs, "status", filter.Status);
        Add(pairs, "moduleId", filter.ModuleId);
        Add(pairs, "correlationKey", filter.CorrelationKey);
        Add(pairs, "integrationId", filter.IntegrationId);
        // Server param name is "resourceContextId" (RunsController), not "contextId" like the
        // Integrations/Connections/Schedules list endpoints -- do not conflate the two (CTX-3A I2).
        Add(pairs, "resourceContextId", filter.ResourceContextId);
        if (filter.CreatedFrom is not null)
            Add(pairs, "createdFrom", filter.CreatedFrom.Value.ToString("o"));
        if (filter.CreatedTo is not null)
            Add(pairs, "createdTo", filter.CreatedTo.Value.ToString("o"));
        if (filter.Take is int take && take > 0)
            pairs.Add($"take={take.ToString(CultureInfo.InvariantCulture)}");

        if (pairs.Count == 0)
            return string.Empty;
        return "?" + string.Join("&", pairs);
    }

    private static void Add(List<string> pairs, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return;
        pairs.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}");
    }

    private async Task<ModuleLifecycleActionResultDto> PostModuleLifecycleActionAsync(
        string route,
        string moduleId,
        string action,
        CancellationToken cancellationToken)
    {
        var response = await _http.PostAsync(route, content: null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<ModuleLifecycleActionResultDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? new ModuleLifecycleActionResultDto(
            Succeeded: false,
            ModuleId: moduleId,
            Action: action,
            State: "Discovered",
            Effect: "Immediate",
            Blockers: [new ModuleLifecycleBlockerDto("no_response", "Server returned no lifecycle action payload.")]);
    }

    public async Task<MeResponse?> GetMeAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("auth/me", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return null;
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            throw new HttpRequestException(
                "Authenticated principal is not linked to a platform user.",
                null,
                HttpStatusCode.Forbidden);
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<MeResponse>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<LocalLoginResponse> LocalLoginAsync(LocalLoginRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("auth/local/login", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new HttpRequestException("Login failed.", null, HttpStatusCode.Unauthorized);
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<LocalLoginResponse>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("Login response was empty.");
    }

    public async Task<LocalLoginResponse> CompleteLocalMfaAsync(LocalMfaChallengeRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("auth/local/mfa", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new HttpRequestException("Login failed.", null, HttpStatusCode.Unauthorized);
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<LocalLoginResponse>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("Login response was empty.");
    }

    public async Task<EmergencyAccessPostureDto> GetEmergencyAccessAsync(CancellationToken cancellationToken = default)
    {
        var response = await _http.GetAsync("emergency-access", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new HttpRequestException("Not authorized to view emergency access.", null, HttpStatusCode.Forbidden);
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<EmergencyAccessPostureDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("Emergency access response was empty.");
    }

    public async Task ChangeLocalPasswordAsync(ChangeLocalPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("auth/local/change-password", request, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return;

        LocalPasswordChangeErrorResponse? error = null;
        try
        {
            error = await response.Content.ReadFromJsonAsync<LocalPasswordChangeErrorResponse>(cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            /* fall through */
        }

        var message = error?.Message ?? "Password change failed.";
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    public async Task<ForgotPasswordResponse> RequestPasswordResetAsync(ForgotPasswordRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("auth/forgot-password", request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<ForgotPasswordResponse>(cancellationToken).ConfigureAwait(false);
        return body ?? new ForgotPasswordResponse("If an eligible account matches, a reset email is on its way.");
    }

    public Task CompletePasswordResetAsync(TokenPasswordRequest request, CancellationToken cancellationToken = default) =>
        PostTokenPasswordAsync("auth/reset-password", request, cancellationToken);

    public Task CompletePasswordSetupAsync(TokenPasswordRequest request, CancellationToken cancellationToken = default) =>
        PostTokenPasswordAsync("auth/setup-password", request, cancellationToken);

    public async Task VerifyContactEmailAsync(VerifyContactEmailRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("auth/verify-contact-email", request, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return;
        var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
        throw new HttpRequestException(msg ?? "This verification link is invalid or has expired.", null, response.StatusCode);
    }

    public async Task<AccountContactEmailDto> GetContactEmailAsync(CancellationToken cancellationToken = default)
    {
        var dto = await _http.GetFromJsonAsync<AccountContactEmailDto>("account/contact-email", cancellationToken).ConfigureAwait(false);
        return dto ?? new AccountContactEmailDto();
    }

    public async Task<AccountContactMutationDto> RequestContactEmailAsync(RequestContactEmailRequest request, CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("account/contact-email", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(msg ?? "Could not update contact email.", null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<AccountContactMutationDto>(cancellationToken).ConfigureAwait(false)
            ?? new AccountContactMutationDto();
    }

    public async Task<AccountContactMutationDto> ResendContactEmailAsync(CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync("account/contact-email/resend", content: null, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(msg ?? "Could not resend verification.", null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<AccountContactMutationDto>(cancellationToken).ConfigureAwait(false)
            ?? new AccountContactMutationDto();
    }

    public async Task<RecentAccountVerificationDto> VerifySecuredAccountAsync(
        VerifySecuredAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync("account/secured/verify", request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(msg ?? "Verification failed.", null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<RecentAccountVerificationDto>(cancellationToken).ConfigureAwait(false)
            ?? new RecentAccountVerificationDto();
    }

    public async Task<SetupInvitationResponse> SendSetupInvitationAsync(
        string userId,
        SetupInvitationRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"users/{Uri.EscapeDataString(userId)}/setup-invitation",
            request ?? new SetupInvitationRequest(null),
            cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(msg ?? "Could not send the setup invitation.", null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<SetupInvitationResponse>(cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Setup invitation response was empty.");
    }

    private async Task PostTokenPasswordAsync(string path, TokenPasswordRequest request, CancellationToken cancellationToken)
    {
        var response = await _http.PostAsJsonAsync(path, request, cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
            return;
        var msg = await TryGetMessageFromResponseAsync(response, cancellationToken).ConfigureAwait(false);
        throw new HttpRequestException(msg ?? "This link is invalid or has expired.", null, response.StatusCode);
    }

    public async Task<AuthSignInOptionsDto> GetAuthSignInOptionsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("auth/sign-in-options", cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<AuthSignInOptionsDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("sign-in-options response was empty.");
    }

    public async Task<AuthUiPolicyDto?> GetAuthUiPolicyAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("config/auth-ui-policy", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AuthUiPolicyDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AuthUiPolicyDto> PatchAuthUiPolicyAsync(UpdateAuthUiPolicyRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PatchAsJsonAsync("config/auth-ui-policy", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
                null,
                response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<AuthUiPolicyDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("auth-ui-policy patch response was empty.");
    }

    public async Task<IReadOnlyList<PlatformSettingResolvedDto>?> ListPlatformSettingsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("config/platform-settings", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto[]>(cancellationToken).ConfigureAwait(false);
        return dto ?? Array.Empty<PlatformSettingResolvedDto>();
    }

    public async Task<PlatformSettingResolvedDto?> GetPlatformSettingAsync(string key, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"config/platform-settings/{Uri.EscapeDataString(key)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<PlatformSettingResolvedDto> SetPlatformSettingAsync(string key, UpdatePlatformSettingRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync($"config/platform-settings/{Uri.EscapeDataString(key)}", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
        {
            var detail = await TryReadManagementApiErrorAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
                null,
                response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("platform-settings put response was empty.");
    }

    public async Task<PlatformSettingResolvedDto?> ResetPlatformSettingAsync(string key, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync($"config/platform-settings/{Uri.EscapeDataString(key)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlatformSettingAllowedValueDto>?> GetPlatformSettingOptionsAsync(
        string key,
        string? integrationId = null,
        CancellationToken cancellationToken = default)
    {
        var path = $"config/platform-settings/{Uri.EscapeDataString(key)}/options";
        if (!string.IsNullOrWhiteSpace(integrationId))
            path += $"?integrationId={Uri.EscapeDataString(integrationId)}";

        using var response = await _http.GetAsync(path, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;

        if (response.StatusCode != HttpStatusCode.OK)
        {
            var detail = await TryReadManagementApiErrorAsync(response, cancellationToken).ConfigureAwait(false);
            var message = string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail;
            throw new HttpRequestException(message, null, response.StatusCode);
        }

        var dtoList = await response.Content.ReadFromJsonAsync<PlatformSettingAllowedValueDto[]>(cancellationToken).ConfigureAwait(false);
        return dtoList;
    }

    public async Task<IReadOnlyList<PlatformSettingResolvedDto>?> ListIntegrationSettingsAsync(
        string integrationId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http
            .GetAsync($"integrations/{Uri.EscapeDataString(integrationId)}/settings", cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto[]>(cancellationToken).ConfigureAwait(false);
        return dto ?? Array.Empty<PlatformSettingResolvedDto>();
    }

    public async Task<PlatformSettingResolvedDto?> GetIntegrationSettingAsync(
        string integrationId,
        string key,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http
            .GetAsync(
                $"integrations/{Uri.EscapeDataString(integrationId)}/settings/{Uri.EscapeDataString(key)}",
                cancellationToken)
            .ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<PlatformSettingResolvedDto> SetIntegrationSettingAsync(
        string integrationId,
        string key,
        UpdatePlatformSettingRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/settings/{Uri.EscapeDataString(key)}",
            request,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.Forbidden)
        {
            var detail = await TryReadManagementApiErrorAsync(response, cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
                null,
                response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("integration-settings put response was empty.");
    }

    public async Task<PlatformSettingResolvedDto?> ResetIntegrationSettingAsync(
        string integrationId,
        string key,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/settings/{Uri.EscapeDataString(key)}",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PlatformSettingResolvedDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlatformSettingAllowedValueDto>?> GetIntegrationSettingOptionsAsync(
        string integrationId,
        string key,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"integrations/{Uri.EscapeDataString(integrationId)}/settings/{Uri.EscapeDataString(key)}/options",
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;

        if (response.StatusCode != HttpStatusCode.OK)
        {
            var detail = await TryReadManagementApiErrorAsync(response, cancellationToken).ConfigureAwait(false);
            var message = string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail;
            throw new HttpRequestException(message, null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<PlatformSettingAllowedValueDto[]>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConfigAuthOverviewDto?> GetConfigAuthOverviewAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("config/auth-overview", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ConfigAuthOverviewDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<EntraTenantListItemDto>?> GetEntraTenantsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("config/auth/entra-tenants", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        var list = await response.Content.ReadFromJsonAsync<EntraTenantListItemDto[]>(cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<EntraTenantListItemDto>();
    }

    public async Task<EntraTenantListItemDto?> GetEntraTenantAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"config/auth/entra-tenants/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EntraTenantListItemDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EntraTenantListItemDto> CreateEntraTenantAsync(CreateEntraTenantRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("config/auth/entra-tenants", request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
                null,
                response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<EntraTenantListItemDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("create entra tenant response was empty.");
    }

    public async Task<EntraTenantListItemDto> PatchEntraTenantAsync(string id, UpdateEntraTenantRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PatchAsJsonAsync(
            $"config/auth/entra-tenants/{Uri.EscapeDataString(id)}",
            request,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.Conflict)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
                null,
                response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
        var dto = await response.Content.ReadFromJsonAsync<EntraTenantListItemDto>(cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("patch entra tenant response was empty.");
    }

    public async Task DeleteEntraTenantAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync($"config/auth/entra-tenants/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
                null,
                response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
    }

    public async Task ActivateEntraTenantAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync(
            $"config/auth/entra-tenants/{Uri.EscapeDataString(id)}/activate",
            content: null,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            var detail = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                string.IsNullOrWhiteSpace(detail) ? response.ReasonPhrase : detail,
                null,
                response.StatusCode);
        }

        response.EnsureSuccessStatusCode();
    }

    public async Task<ValidateOpenIdResponseDto?> ValidateEntraTenantOpenIdAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync(
            $"config/auth/entra-tenants/{Uri.EscapeDataString(id)}/validate-openid",
            content: null,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ValidateOpenIdResponseDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EntraDirectoryUsersApiDto?> SearchEntraDirectoryUsersAsync(
        string id,
        string? search = null,
        int top = 25,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"config/auth/entra-tenants/{Uri.EscapeDataString(id)}/directory/users",
            new EntraDirectorySearchRequestDto(search, top),
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EntraDirectoryUsersApiDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<EntraDirectoryGroupsApiDto?> SearchEntraDirectoryGroupsAsync(
        string id,
        string? search = null,
        int top = 25,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"config/auth/entra-tenants/{Uri.EscapeDataString(id)}/directory/groups",
            new EntraDirectorySearchRequestDto(search, top),
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<EntraDirectoryGroupsApiDto>(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ManagedContactSummaryDto>?> ListManagedContactsAsync(
        string? query,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var url = $"managed-contacts?take={take}";
        if (!string.IsNullOrWhiteSpace(query))
            url += $"&query={Uri.EscapeDataString(query.Trim())}";
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<IReadOnlyList<ManagedContactSummaryDto>>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ManagedContactDetailDto?> GetManagedContactAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"managed-contacts/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ManagedContactDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ManagedContactDetailDto?> CreateManagedContactAsync(
        CreateManagedContactRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "managed-contacts",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ManagedContactDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ManagedContactDetailDto?> UpdateManagedContactAsync(
        string id,
        UpdateManagedContactRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"managed-contacts/{Uri.EscapeDataString(id)}",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ManagedContactDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ManagedContactDetailDto?> SetManagedContactEnabledAsync(
        string id,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"managed-contacts/{Uri.EscapeDataString(id)}/enabled",
            new SetManagedContactEnabledRequest(isEnabled),
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ManagedContactDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ImportEntraUsersResponseDto?> ImportEntraUsersToManagedContactsAsync(
        ImportEntraUsersRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "managed-contacts/import/entra-users",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ImportEntraUsersResponseDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ManagedContactGroupSummaryDto>?> ImportEntraGroupsMetadataAsync(
        ImportEntraGroupsRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "managed-contacts/import/entra-groups",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<IReadOnlyList<ManagedContactGroupSummaryDto>>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ManagedContactDetailDto?> LinkManagedContactToUserAsync(
        string id,
        LinkManagedContactUserRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"managed-contacts/{Uri.EscapeDataString(id)}/link-user",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ManagedContactDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ManagedContactDetailDto?> UnlinkManagedContactUserAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsync(
            $"managed-contacts/{Uri.EscapeDataString(id)}/unlink-user",
            content: null,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ManagedContactDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<NotificationDefinitionSummaryDto>> ListNotificationDefinitionsAsync(
        string? integrationId = null,
        string? eventType = null,
        bool? enabled = null,
        string? origin = null,
        int take = 100,
        CancellationToken cancellationToken = default)
    {
        var query = new List<string> { $"take={take}" };
        if (!string.IsNullOrWhiteSpace(integrationId))
            query.Add($"integrationId={Uri.EscapeDataString(integrationId.Trim())}");
        if (!string.IsNullOrWhiteSpace(eventType))
            query.Add($"eventType={Uri.EscapeDataString(eventType.Trim())}");
        if (enabled is not null)
            query.Add($"enabled={enabled.Value.ToString().ToLowerInvariant()}");
        if (!string.IsNullOrWhiteSpace(origin))
            query.Add($"origin={Uri.EscapeDataString(origin.Trim())}");
        var path = $"notification-definitions?{string.Join("&", query)}";
        var list = await _http.GetFromJsonAsync<NotificationDefinitionSummaryDto[]>(path, ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<NotificationDefinitionSummaryDto>();
    }

    public async Task<NotificationDefinitionDetailDto?> GetNotificationDefinitionAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"notification-definitions/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationDefinitionDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotificationDefinitionDetailDto?> SetNotificationDefinitionEnabledAsync(
        string id,
        bool isEnabled,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PatchAsJsonAsync(
            $"notification-definitions/{Uri.EscapeDataString(id)}/enabled",
            new SetNotificationDefinitionEnabledRequest(isEnabled),
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationDefinitionDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<RenderedNotificationSnapshotDto> RenderNotificationPreviewAsync(
        string definitionId,
        RenderNotificationPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"notification-definitions/{Uri.EscapeDataString(definitionId)}/render-preview",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RenderedNotificationSnapshotDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Unexpected null response from RenderNotificationPreview.");
    }

    public async Task<RenderedNotificationSnapshotDto> RenderNotificationPreviewDraftAsync(
        RenderNotificationPreviewRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "notification-definitions/render-preview",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RenderedNotificationSnapshotDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Unexpected null response from RenderNotificationPreviewDraft.");
    }

    public async Task<IReadOnlyList<PlatformEventCatalogEntryDto>> ListPlatformEventCatalogAsync(
        CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<PlatformEventCatalogEntryDto[]>(
            "platform-events/catalog",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<PlatformEventCatalogEntryDto>();
    }

    public async Task<PlatformEventCatalogEntryDto?> GetPlatformEventCatalogEntryAsync(
        string eventType,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"platform-events/catalog/{Uri.EscapeDataString(eventType)}",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PlatformEventCatalogEntryDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotificationValidationResultDto> ValidateNotificationDefinitionAsync(
        ValidateNotificationDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "notification-definitions/validate",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationValidationResultDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Unexpected null response from ValidateNotificationDefinition.");
    }

    public async Task<NotificationDefinitionDetailDto> CreateNotificationDefinitionAsync(
        CreateNotificationDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "notification-definitions",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationDefinitionDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Unexpected null response from CreateNotificationDefinition.");
    }

    public async Task<NotificationDefinitionDetailDto?> UpdateNotificationDefinitionAsync(
        string id,
        UpdateNotificationDefinitionRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"notification-definitions/{Uri.EscapeDataString(id)}",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationDefinitionDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteNotificationDefinitionAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync($"notification-definitions/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false); // house convention; never bare EnsureSuccessStatusCode
    }

    public async Task<IReadOnlyList<NotificationSubscriptionDto>> ListNotificationSubscriptionsByDefinitionAsync(
        string definitionId,
        CancellationToken cancellationToken = default)
    {
        var list = await _http.GetFromJsonAsync<NotificationSubscriptionDto[]>(
            $"notification-definitions/{Uri.EscapeDataString(definitionId)}/subscriptions",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<NotificationSubscriptionDto>();
    }

    public async Task<IReadOnlyList<NotificationSubscriptionDto>> ListNotificationSubscriptionsByIntegrationAsync(
        string integrationId,
        string? definitionId = null,
        CancellationToken cancellationToken = default)
    {
        var query = string.IsNullOrWhiteSpace(definitionId)
            ? ""
            : $"?definitionId={Uri.EscapeDataString(definitionId.Trim())}";
        var list = await _http.GetFromJsonAsync<NotificationSubscriptionDto[]>(
            $"integrations/{Uri.EscapeDataString(integrationId)}/notification-subscriptions{query}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<NotificationSubscriptionDto>();
    }

    public async Task<NotificationSubscriptionDto> AddNotificationSubscriptionAsync(
        string definitionId,
        AddNotificationSubscriptionRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"notification-definitions/{Uri.EscapeDataString(definitionId)}/subscriptions",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationSubscriptionDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Unexpected null response from AddNotificationSubscription.");
    }

    public async Task<NotificationSubscriptionDto?> PatchNotificationSubscriptionAsync(
        string definitionId,
        string subscriptionId,
        PatchNotificationSubscriptionRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PatchAsJsonAsync(
            $"notification-definitions/{Uri.EscapeDataString(definitionId)}/subscriptions/{Uri.EscapeDataString(subscriptionId)}",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationSubscriptionDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveNotificationSubscriptionAsync(
        string definitionId,
        string subscriptionId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"notification-definitions/{Uri.EscapeDataString(definitionId)}/subscriptions/{Uri.EscapeDataString(subscriptionId)}",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return;
        response.EnsureSuccessStatusCode();
    }

    public async Task<NotificationRecipientResolutionPreviewDto> ResolveNotificationRecipientsAsync(
        string definitionId,
        ResolveNotificationRecipientsRequest request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"notification-definitions/{Uri.EscapeDataString(definitionId)}/recipients/resolve",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest)
            await EnsureSuccessOrThrowAsync(response, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationRecipientResolutionPreviewDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Unexpected null response from ResolveNotificationRecipients.");
    }

    public async Task<IReadOnlyList<NotificationInstanceSummaryDto>> ListNotificationInstancesAsync(
        string? integrationId = null,
        string? definitionId = null,
        string? incidentId = null,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var query = new List<string> { $"take={take}" };
        if (!string.IsNullOrWhiteSpace(integrationId))
            query.Add($"integrationId={Uri.EscapeDataString(integrationId.Trim())}");
        if (!string.IsNullOrWhiteSpace(definitionId))
            query.Add($"definitionId={Uri.EscapeDataString(definitionId.Trim())}");
        if (!string.IsNullOrWhiteSpace(incidentId))
            query.Add($"incidentId={Uri.EscapeDataString(incidentId.Trim())}");
        var path = $"notification-instances?{string.Join("&", query)}";
        var list = await _http.GetFromJsonAsync<NotificationInstanceSummaryDto[]>(path, ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<NotificationInstanceSummaryDto>();
    }

    public async Task<IReadOnlyList<PersonalNotificationInboxItemDto>> GetMyNotificationsAsync(
        string readFilter = "all",
        int take = 50,
        string? integrationId = null,
        string? kind = null,
        CancellationToken cancellationToken = default)
    {
        var query = new List<string>
        {
            $"readFilter={Uri.EscapeDataString(readFilter)}",
            $"take={take}",
        };
        if (!string.IsNullOrWhiteSpace(integrationId))
            query.Add($"integrationId={Uri.EscapeDataString(integrationId.Trim())}");
        if (!string.IsNullOrWhiteSpace(kind))
            query.Add($"kind={Uri.EscapeDataString(kind.Trim())}");
        var path = $"me/notifications?{string.Join("&", query)}";
        var list = await _http.GetFromJsonAsync<PersonalNotificationInboxItemDto[]>(path, ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
        return list ?? Array.Empty<PersonalNotificationInboxItemDto>();
    }

    public async Task<IReadOnlyList<PersonalNotificationEmailPreferenceDto>> GetMyNotificationEmailPreferencesAsync(
        CancellationToken cancellationToken = default)
    {
        var list = await _http
            .GetFromJsonAsync<PersonalNotificationEmailPreferenceDto[]>(
                "me/notification-subscriptions",
                ApiJsonReadOptions,
                cancellationToken)
            .ConfigureAwait(false);
        return list ?? Array.Empty<PersonalNotificationEmailPreferenceDto>();
    }

    public async Task<PersonalNotificationEmailPreferenceDto> SetMyNotificationEmailPreferenceAsync(
        string definitionId,
        bool emailEnabled,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PutAsJsonAsync(
                $"me/notification-subscriptions/{Uri.EscapeDataString(definitionId)}",
                new SetPersonalNotificationEmailPreferenceRequest { EmailEnabled = emailEnabled },
                ApiJsonWriteOptions,
                cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PersonalNotificationEmailPreferenceDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false))!;
    }

    public async Task<NotificationToastDeltaResponseDto> GetNotificationToastDeltaAsync(
        DateTimeOffset? afterCreatedAtUtc, string? afterId, CancellationToken cancellationToken = default)
    {
        // The composite cursor is "both or neither" -- the server-side guard
        // (SqlNotificationUserInboxStore.ListToastDeltaAsync) rejects a mismatched pair with a 400. Fail
        // fast, client-side, on the same contract violation rather than silently building a URL with only
        // one half of the pair and turning a local bug into a remote 400.
        if ((afterCreatedAtUtc is null) != (afterId is null))
            throw new ArgumentException(
                $"{nameof(afterCreatedAtUtc)} and {nameof(afterId)} must both be provided or both be null; " +
                "the composite cursor requires both or neither.",
                nameof(afterId));

        var query = new List<string>();
        if (afterCreatedAtUtc is not null)
            query.Add($"afterCreatedAtUtc={Uri.EscapeDataString(afterCreatedAtUtc.Value.ToString("O"))}");
        if (afterId is not null)
            query.Add($"afterId={Uri.EscapeDataString(afterId)}");
        var path = query.Count > 0 ? $"me/notifications/toast-delta?{string.Join("&", query)}" : "me/notifications/toast-delta";
        var dto = await _http.GetFromJsonAsync<NotificationToastDeltaResponseDto>(path, ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
        return dto ?? new NotificationToastDeltaResponseDto();
    }

    // --- Account: profile, personal preferences, avatar (AUP-1) ---

    public async Task<AccountProfileDto?> GetAccountProfileAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync("account/profile", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content
            .ReadFromJsonAsync<AccountProfileDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<AccountProfileDto> UpdateAccountProfileAsync(
        string? displayName,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
                "account/profile",
                new UpdateAccountProfileRequestDto { DisplayName = displayName },
                ApiJsonWriteOptions,
                cancellationToken)
            .ConfigureAwait(false);
        await EnsureAccountSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content
            .ReadFromJsonAsync<AccountProfileDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false))!;
    }

    public async Task<UserPreferencesDto> GetAccountPreferencesAsync(CancellationToken cancellationToken = default)
    {
        var dto = await _http
            .GetFromJsonAsync<UserPreferencesDto>("account/preferences", ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
        return dto ?? new UserPreferencesDto();
    }

    public async Task<UserPreferencesDto> UpdateAccountPreferencesAsync(
        UpdateUserPreferencesRequestDto request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http
            .PutAsJsonAsync("account/preferences", request, ApiJsonWriteOptions, cancellationToken)
            .ConfigureAwait(false);
        await EnsureAccountSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content
            .ReadFromJsonAsync<UserPreferencesDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false))!;
    }

    public async Task<IReadOnlyList<AvatarOptionDto>> GetAvatarOptionsAsync(CancellationToken cancellationToken = default)
    {
        var list = await _http
            .GetFromJsonAsync<AvatarOptionDto[]>("account/avatar/options", ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
        return list ?? Array.Empty<AvatarOptionDto>();
    }

    public async Task<AccountAvatarDto> SelectAvatarAsync(
        string optionId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
                "account/avatar/selection",
                new SelectAvatarRequestDto { OptionId = optionId },
                ApiJsonWriteOptions,
                cancellationToken)
            .ConfigureAwait(false);
        await EnsureAccountSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content
            .ReadFromJsonAsync<AccountAvatarDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false))!;
    }

    public async Task<AccountAvatarDto> UploadAvatarAsync(
        byte[] content,
        string fileName,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(content);
        if (!string.IsNullOrWhiteSpace(contentType)
            && MediaTypeHeaderValue.TryParse(contentType, out var parsed))
        {
            fileContent.Headers.ContentType = parsed;
        }

        form.Add(fileContent, "file", fileName);

        using var response = await _http.PostAsync("account/avatar", form, cancellationToken).ConfigureAwait(false);
        await EnsureAccountSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content
            .ReadFromJsonAsync<AccountAvatarDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false))!;
    }

    public async Task<AccountAvatarDto> ResetAvatarAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync("account/avatar", cancellationToken).ConfigureAwait(false);
        await EnsureAccountSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content
            .ReadFromJsonAsync<AccountAvatarDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false))!;
    }

    public async Task<AccountAvatarImageDto?> GetAccountAvatarImageAsync(
        int size,
        string? version,
        CancellationToken cancellationToken = default)
    {
        var path = $"account/avatar/image?size={size}";
        if (!string.IsNullOrWhiteSpace(version))
            path += $"&v={Uri.EscapeDataString(version)}";

        using var response = await _http.GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound
            or HttpStatusCode.Unauthorized
            or HttpStatusCode.Forbidden)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var mediaType = response.Content.Headers.ContentType?.MediaType ?? "image/png";
        return new AccountAvatarImageDto(mediaType, bytes);
    }

    public async Task<IReadOnlyList<NotificationPreferenceDto>> GetAccountNotificationPreferencesAsync(
        CancellationToken cancellationToken = default)
    {
        var list = await _http
            .GetFromJsonAsync<NotificationPreferenceDto[]>(
                "account/notification-preferences",
                ApiJsonReadOptions,
                cancellationToken)
            .ConfigureAwait(false);
        return list ?? Array.Empty<NotificationPreferenceDto>();
    }

    public async Task<NotificationPreferenceDto> SetAccountNotificationPreferenceAsync(
        string definitionId,
        bool? emailEnabled,
        bool? toastEnabled,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
                $"account/notification-preferences/{Uri.EscapeDataString(definitionId)}",
                new SetNotificationPreferenceRequestDto { EmailEnabled = emailEnabled, ToastEnabled = toastEnabled },
                ApiJsonWriteOptions,
                cancellationToken)
            .ConfigureAwait(false);
        await EnsureAccountSuccessAsync(response, cancellationToken).ConfigureAwait(false);
        return (await response.Content
            .ReadFromJsonAsync<NotificationPreferenceDto>(ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false))!;
    }

    /// <summary>
    /// Surfaces the server's ProblemDetails message so account forms can show the actual validation
    /// failure instead of a bare status code.
    /// </summary>
    private static async Task EnsureAccountSuccessAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var message = await ReadProblemMessageAsync(response, cancellationToken).ConfigureAwait(false);
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    private static async Task<string> ReadProblemMessageAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            var problem = await response.Content
                .ReadFromJsonAsync<ValidationProblemPayload>(ApiJsonReadOptions, cancellationToken)
                .ConfigureAwait(false);

            var fromErrors = problem?.Errors?
                .SelectMany(e => e.Value ?? [])
                .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m));
            if (!string.IsNullOrWhiteSpace(fromErrors))
                return fromErrors!;

            if (!string.IsNullOrWhiteSpace(problem?.Detail))
                return problem!.Detail!;

            if (!string.IsNullOrWhiteSpace(problem?.Title))
                return problem!.Title!;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or HttpRequestException)
        {
            // Non-ProblemDetails body: fall through to the generic message below.
        }

        return $"The request failed with status {(int)response.StatusCode}.";
    }

    private sealed record ValidationProblemPayload(
        string? Title,
        string? Detail,
        Dictionary<string, string[]?>? Errors);

    public async Task<PersonalNotificationUnreadCountDto> GetMyUnreadNotificationCountAsync(
        CancellationToken cancellationToken = default)
    {
        var dto = await _http
            .GetFromJsonAsync<PersonalNotificationUnreadCountDto>("me/notifications/unread-count", ApiJsonReadOptions, cancellationToken)
            .ConfigureAwait(false);
        return dto ?? new PersonalNotificationUnreadCountDto();
    }

    public async Task MarkMyNotificationReadAsync(string inboxItemId, CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PostAsync($"me/notifications/{Uri.EscapeDataString(inboxItemId)}/mark-read", content: null, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task MarkMyNotificationUnreadAsync(string inboxItemId, CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PostAsync($"me/notifications/{Uri.EscapeDataString(inboxItemId)}/mark-unread", content: null, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<PersonalNotificationMarkAllReadResultDto> MarkAllMyNotificationsReadAsync(
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsync("me/notifications/mark-all-read", content: null, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PersonalNotificationMarkAllReadResultDto>(ApiJsonReadOptions, cancellationToken)
               ?? new PersonalNotificationMarkAllReadResultDto();
    }

    public async Task RecordMyNotificationsMenuViewedAsync(int take = 20, CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PostAsync($"me/notifications/record-menu-viewed?take={take}", content: null, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task RecordMyNotificationsPageViewedAsync(
        IReadOnlyList<string> inboxItemIds,
        CancellationToken cancellationToken = default)
    {
        var response = await _http
            .PostAsJsonAsync("me/notifications/record-page-viewed", inboxItemIds, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    public async Task<NotificationInstanceDetailDto?> GetNotificationInstanceAsync(string id, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"notification-instances/{Uri.EscapeDataString(id)}", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationInstanceDetailDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<NotificationDeliveryOutboxDto>> ListNotificationInstanceOutboxAsync(
        string instanceId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync($"notification-instances/{Uri.EscapeDataString(instanceId)}/outbox", cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return Array.Empty<NotificationDeliveryOutboxDto>();
        response.EnsureSuccessStatusCode();
        var list = await response.Content.ReadFromJsonAsync<NotificationDeliveryOutboxDto[]>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
        return list ?? Array.Empty<NotificationDeliveryOutboxDto>();
    }

    public async Task<NotificationDeliveryHealthSummaryDto> GetNotificationDeliveryHealthAsync(
        string? definitionId = null,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var query = $"take={take}";
        if (!string.IsNullOrWhiteSpace(definitionId))
            query += $"&definitionId={Uri.EscapeDataString(definitionId.Trim())}";
        var dto = await _http.GetFromJsonAsync<NotificationDeliveryHealthSummaryDto>(
            $"notification-diagnostics/health?{query}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("Unexpected null response from GetNotificationDeliveryHealth.");
    }

    public async Task<NotificationIntegrationDiagnosticsDto> GetNotificationIntegrationDiagnosticsAsync(
        string integrationId,
        string? definitionId = null,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var query = $"take={take}";
        if (!string.IsNullOrWhiteSpace(definitionId))
            query += $"&definitionId={Uri.EscapeDataString(definitionId.Trim())}";
        var dto = await _http.GetFromJsonAsync<NotificationIntegrationDiagnosticsDto>(
            $"notification-diagnostics/by-integration/{Uri.EscapeDataString(integrationId)}?{query}",
            ApiJsonReadOptions,
            cancellationToken).ConfigureAwait(false);
        return dto ?? throw new InvalidOperationException("Unexpected null response from GetNotificationIntegrationDiagnostics.");
    }

    public async Task<NotificationIncidentDiagnosticsDto?> GetNotificationIncidentDiagnosticsAsync(
        string attentionIncidentId,
        string? definitionId = null,
        int take = 50,
        CancellationToken cancellationToken = default)
    {
        var query = $"take={take}";
        if (!string.IsNullOrWhiteSpace(definitionId))
            query += $"&definitionId={Uri.EscapeDataString(definitionId.Trim())}";
        using var response = await _http.GetAsync(
            $"notification-diagnostics/by-incident/{Uri.EscapeDataString(attentionIncidentId)}?{query}",
            cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NotificationIncidentDiagnosticsDto>(ApiJsonReadOptions, cancellationToken).ConfigureAwait(false);
    }

    public async Task<NotificationConfigurationDiagnosticsDto> GetNotificationConfigurationDiagnosticsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            "notification-diagnostics/configuration",
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<NotificationConfigurationDiagnosticsDto>(
                ApiJsonReadOptions,
                cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<NotificationSmtpTestResultDto> SendNotificationSmtpTestAsync(
        NotificationSmtpTestRequestDto request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "notification-diagnostics/smtp-test",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<NotificationSmtpTestResultDto>(
                ApiJsonReadOptions,
                cancellationToken).ConfigureAwait(false))!;
    }

    public async Task<PlatformNotificationPipelineTestResultDto> RunPlatformNotificationPipelineTestAsync(
        PlatformNotificationPipelineTestRequestDto request,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "notification-diagnostics/platform-pipeline-test",
            request,
            ApiJsonWriteOptions,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlatformNotificationPipelineTestResultDto>(
                ApiJsonReadOptions,
                cancellationToken).ConfigureAwait(false))!;
    }

    private static async Task EnsureSuccessOrThrowAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode)
            return;

        var detail = await TryReadManagementApiErrorAsync(response, cancellationToken).ConfigureAwait(false);
        var message = string.IsNullOrWhiteSpace(detail)
            ? $"{(int)response.StatusCode} {response.ReasonPhrase}"
            : detail;
        throw new HttpRequestException(message, null, response.StatusCode);
    }

    private static async Task<string?> TryReadManagementApiErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? raw;
        try
        {
            raw = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }

        return ParseManagementApiErrorPayload(raw);
    }

    /// <summary>
    /// Extracts a human-readable message from API error JSON (anonymous <c>{ error }</c>, ProblemDetails, validation <c>errors</c>).
    /// Uses string-based parsing so Blazor WASM and case/culture variations behave consistently.
    /// </summary>
    private static string? ParseManagementApiErrorPayload(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var trimmed = raw.TrimStart();
        if (trimmed.Length == 0)
            return null;
        if (trimmed[0] != '{' && trimmed[0] != '[')
            return raw.Length > 512 ? raw[..512] + "…" : raw;

        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return raw.Length > 512 ? raw[..512] + "…" : raw;

            if (TryGetPropertyIgnoreCase(root, "error", out var errEl) && errEl.ValueKind == JsonValueKind.String)
            {
                var s = errEl.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                    return s;
            }

            if (TryGetPropertyIgnoreCase(root, "message", out var messageEl) && messageEl.ValueKind == JsonValueKind.String)
            {
                var s = messageEl.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                    return s;
            }

            string? title = null;
            if (TryGetPropertyIgnoreCase(root, "title", out var titleEl) && titleEl.ValueKind == JsonValueKind.String)
                title = titleEl.GetString();

            var details = FormatValidationErrorsIgnoreCase(root);
            if (!string.IsNullOrWhiteSpace(details))
                return string.IsNullOrWhiteSpace(title) ? details : $"{title}: {details}";

            if (!string.IsNullOrWhiteSpace(title))
                return title;

            if (TryGetPropertyIgnoreCase(root, "detail", out var detailEl) && detailEl.ValueKind == JsonValueKind.String)
            {
                var d = detailEl.GetString();
                if (!string.IsNullOrWhiteSpace(d))
                    return d;
            }
        }
        catch (JsonException)
        {
            return raw.Length > 512 ? raw[..512] + "…" : raw;
        }

        return raw.Length > 512 ? raw[..512] + "…" : raw;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var p in obj.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = p.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? FormatValidationErrorsIgnoreCase(JsonElement root)
    {
        if (!TryGetPropertyIgnoreCase(root, "errors", out var errors) || errors.ValueKind != JsonValueKind.Object)
            return null;

        var parts = new List<string>();
        foreach (var field in errors.EnumerateObject())
        {
            if (field.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in field.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var msg = item.GetString();
                        if (!string.IsNullOrWhiteSpace(msg))
                            parts.Add($"{field.Name}: {msg}");
                    }
                }
            }
            else if (field.Value.ValueKind == JsonValueKind.String)
            {
                var msg = field.Value.GetString();
                if (!string.IsNullOrWhiteSpace(msg))
                    parts.Add($"{field.Name}: {msg}");
            }
        }

        return parts.Count == 0 ? null : string.Join("; ", parts);
    }
}
