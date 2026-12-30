using Apperture.Core.Application.PlatformEvents;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Workflow;
using Apperture.ModuleSdk.Abstractions;
using Apperture.Persistence.SqlServer;
using Apperture.Persistence.SqlServer.Options;
using Apperture.RuntimePlane.Abstractions;
using Apperture.RuntimePlane.Engine;
using Apperture.RuntimePlane.Engine.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Apperture.RuntimeHost.Windows.WorkerHost;

/// <summary>
/// Instance-plane worker that consumes persisted workflow start requests and drives a minimal execution lifecycle.
/// </summary>
public sealed class StartRequestWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<StartRequestWorker> _logger;
    private readonly TimeSpan _pollInterval;
    private readonly string _workerId;
    private readonly string? _runtimeId;
    private readonly RuntimeShutdownRequestApplier _shutdownApplier = new();
    private readonly IOptions<WorkflowStartRequestLeaseOptions> _leaseOptions;
    private readonly IOptions<OperationStartRequestLeaseOptions> _operationLeaseOptions;
    private readonly IOptions<StepExecutionOptions> _stepExecution;
    private readonly IHostApplicationLifetime _appLifetime;

    public StartRequestWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<StartRequestWorker> logger,
        IOptions<WorkflowStartRequestLeaseOptions> leaseOptions,
        IOptions<OperationStartRequestLeaseOptions> operationLeaseOptions,
        IOptions<StepExecutionOptions> stepExecution,
        IOptions<RuntimeHostIdentityOptions> runtimeHostIdentityOptions,
        IHostApplicationLifetime appLifetime)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _pollInterval = TimeSpan.FromSeconds(2);
        // Truncate safely: string length may be < 64 depending on machine name format.
        var rawWorkerId = $"windows-worker:{Environment.MachineName}:{Guid.NewGuid():N}";
        _workerId = rawWorkerId.Length <= 64 ? rawWorkerId : rawWorkerId[..64];
        _runtimeId = runtimeHostIdentityOptions.Value.RuntimeId;
        _leaseOptions = leaseOptions;
        _operationLeaseOptions = operationLeaseOptions;
        _stepExecution = stepExecution;
        _appLifetime = appLifetime;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("StartRequestWorker started. WorkerId={WorkerId}", _workerId);

        // Looked for before the first claim, and then beside the runs, so a long step cannot hold a shutdown request up.
        if (!await TryApplyShutdownAsync(stoppingToken).ConfigureAwait(false))
            await Task.WhenAll(ProcessRequestsAsync(stoppingToken), WatchForShutdownAsync(stoppingToken)).ConfigureAwait(false);

        _logger.LogInformation("StartRequestWorker stopped. WorkerId={WorkerId}", _workerId);
    }

    private async Task WatchForShutdownAsync(CancellationToken stoppingToken)
    {
        try
        {
            do
                await Task.Delay(_pollInterval, stoppingToken).ConfigureAwait(false);
            while (!await TryApplyShutdownAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // normal shutdown
        }
    }

    /// <summary>True when a shutdown was asked for and the host is now stopping.</summary>
    private async Task<bool> TryApplyShutdownAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();
            if (!await _shutdownApplier.TryApplyQueuedShutdownAsync(db, _runtimeId, _workerId, stoppingToken).ConfigureAwait(false))
                return false;
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "Looking for a shutdown request failed. It is tried again.");
            return false;
        }
        catch (Exception)
        {
            return false;
        }

        _logger.LogWarning("Applied runtime shutdown request. Stopping worker host.");
        _appLifetime.StopApplication();
        return true;
    }

    private async Task ProcessRequestsAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppertureDbContext>();

                // Each step runs in a scope of its own, apart from the context the processors save the run with.
                var executor = new ScopedStepExecutor(_scopeFactory);
                var definitionResolver = scope.ServiceProvider.GetRequiredService<IWorkflowDefinitionResolver>();
                var moduleRegistry = scope.ServiceProvider.GetRequiredService<IModuleRegistryService>();
                var audit = scope.ServiceProvider.GetService<IAuditService>();
                var integrationExecution = scope.ServiceProvider.GetService<IOptions<IntegrationExecutionOptions>>();
                var lifecycleEmitter = scope.ServiceProvider.GetService<ExecutionLifecyclePlatformEventEmitter>();
                var procedures = scope.ServiceProvider.GetRequiredService<IProcedureRegistryService>();
                var timeLimits = scope.ServiceProvider.GetRequiredService<IIntegrationSettingsResolver>();
                var processor = new WorkflowStartRequestProcessor(
                    db,
                    executor,
                    definitionResolver,
                    _workerId,
                    _leaseOptions,
                    procedures,
                    _logger,
                    moduleRegistry,
                    audit,
                    integrationExecution,
                    lifecycleEmitter,
                    _stepExecution,
                    timeLimits);
                var operationRegistry = scope.ServiceProvider.GetRequiredService<IOperationRegistryService>();
                var operationProcessor = new OperationStartRequestProcessor(
                    db,
                    executor,
                    operationRegistry,
                    _workerId,
                    _operationLeaseOptions,
                    procedures,
                    _logger,
                    moduleRegistry,
                    audit,
                    integrationExecution,
                    lifecycleEmitter,
                    _stepExecution,
                    timeLimits);

                // Best-effort: attempt a small batch each poll. The database compares the expiry with its own clock, as the claim itself does.
                var pending = await db.WorkflowStartRequests.AsNoTracking()
                    .Where(x =>
                        (x.Status == WorkflowLifecycleStatusNames.Requested && x.ClaimedAt == null) ||
                        (x.Status == WorkflowLifecycleStatusNames.Running && (x.ClaimExpiresAt == null || x.ClaimExpiresAt < DateTimeOffset.UtcNow)) ||
                        (x.Status == WorkflowLifecycleStatusNames.Parked && db.WorkflowExternalControlRequests.Any(c =>
                            c.RunId == x.RunId &&
                            c.ControlKind == WorkflowExternalControlKindNames.Resume &&
                            c.Status == WorkflowExternalControlStatusNames.Queued)))
                    .OrderBy(x => x.CreatedAt)
                    .Select(x => x.RunId)
                    .Take(10)
                    .ToListAsync(stoppingToken);

                foreach (var runId in pending)
                {
                    if (stoppingToken.IsCancellationRequested)
                        break;

                    var claimed = await processor.TryClaimAsync(runId, stoppingToken);
                    if (!claimed)
                        continue;

                    await processor.ProcessClaimedAsync(runId, stoppingToken);

                    // SDK-4B: best-effort reconcile per-item retry attempts linked to this child run.
                    try
                    {
                        var reconcile = scope.ServiceProvider
                            .GetService<Apperture.Core.Application.OperationItems.IOperationItemRetryReconciliationService>();
                        if (reconcile is not null)
                            await reconcile.ReconcileByChildRunAsync(runId, stoppingToken).ConfigureAwait(false);
                    }
                    catch (Exception reconcileEx)
                    {
                        _logger.LogWarning(
                            reconcileEx,
                            "Operation item retry reconciliation failed after run completion. RunId={RunId}",
                            runId);
                    }
                }

                // Best-effort: attempt to process a small batch of operation starts each poll.
                var pendingOperations = await db.OperationStartRequests.AsNoTracking()
                    .Where(x =>
                        (x.Status == WorkflowLifecycleStatusNames.Requested && x.ClaimedAt == null) ||
                        (x.Status == WorkflowLifecycleStatusNames.Running && (x.ClaimExpiresAt == null || x.ClaimExpiresAt < DateTimeOffset.UtcNow)))
                    .OrderBy(x => x.CreatedAt)
                    .Select(x => x.RunId)
                    .Take(10)
                    .ToListAsync(stoppingToken);

                foreach (var runId in pendingOperations)
                {
                    if (stoppingToken.IsCancellationRequested)
                        break;

                    var claimed = await operationProcessor.TryClaimAsync(runId, stoppingToken);
                    if (!claimed)
                        continue;

                    await operationProcessor.ProcessClaimedAsync(runId, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // normal shutdown
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "StartRequestWorker loop error.");
            }

            try
            {
                await Task.Delay(_pollInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}

