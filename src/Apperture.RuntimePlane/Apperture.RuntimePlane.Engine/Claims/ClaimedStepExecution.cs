using Apperture.Core.Application.OperationItems;
using Apperture.Core.Application.PlatformEvents;
using Apperture.Persistence.SqlServer;
using Apperture.RuntimePlane.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Apperture.RuntimePlane.Engine.Claims;

/// <summary>The execution scope of a step that runs under a claim.</summary>
public sealed record ClaimedStepExecutionScope(StartClaim Claim, StepEventBuffer Events) : WorkflowStepExecutionScope;

/// <summary>The claimed step that a service scope belongs to. Empty in every other scope.</summary>
public sealed class CurrentStep
{
    public ClaimedStepExecutionScope? Scope { get; internal set; }
}

/// <summary>
/// Runs each step in a service scope of its own. The step's services have their own database context, so what they save is not mixed with the
/// processor's unsaved changes, and nothing they leave behind reaches the next step.
/// </summary>
public sealed class ScopedStepExecutor(IServiceScopeFactory scopes) : IWorkflowExecutor
{
    public async ValueTask<object?> ExecuteStepAsync(
        WorkflowDefinition definition,
        string stepName,
        WorkflowInstance instance,
        IReadOnlyDictionary<string, object?>? parameters,
        string? integrationId,
        WorkflowStepExecutionScope? executionScope,
        CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<CurrentStep>().Scope = executionScope as ClaimedStepExecutionScope;
        return await scope.ServiceProvider.GetRequiredService<IWorkflowExecutor>()
            .ExecuteStepAsync(definition, stepName, instance, parameters, integrationId, executionScope, cancellationToken)
            .ConfigureAwait(false);
    }
}

/// <summary>Holds a step's events back until its outcome is saved. Outside a step, events are saved at once.</summary>
public sealed class StepPlatformEventStore(SqlPlatformEventStore inner, CurrentStep current) : IPlatformEventStore
{
    public ValueTask<PlatformEventEnvelope> AppendAsync(PlatformEventEnvelope envelope, CancellationToken cancellationToken = default)
    {
        if (current.Scope is not { } step)
            return inner.AppendAsync(envelope, cancellationToken);
        step.Events.Add(envelope);
        return ValueTask.FromResult(envelope);
    }

    public ValueTask<PlatformEventQueryPage> QueryAsync(PlatformEventQuery query, CancellationToken cancellationToken = default) =>
        inner.QueryAsync(query, cancellationToken);
}

/// <summary>
/// Saves a step's operation items as they happen, so progress shows, but only while the step's claim holds. Throws
/// <see cref="StartClaimLostException"/> into the step when it no longer does.
/// </summary>
public sealed class ClaimedOperationItemStore(SqlOperationItemStore inner, AppertureDbContext db, CurrentStep current) : IOperationItemStore
{
    public Task<OperationGroup> BeginGroupAsync(BeginOperationGroupRequest request, CancellationToken cancellationToken = default) =>
        WriteAsync(() => inner.BeginGroupAsync(request, cancellationToken), x => inner.GetGroupAsync(x.OperationGroupId, CancellationToken.None), cancellationToken);

    public Task<OperationItem> AppendItemAsync(AppendOperationItemRequest request, CancellationToken cancellationToken = default) =>
        WriteAsync(() => inner.AppendItemAsync(request, cancellationToken), x => inner.GetItemAsync(x.OperationItemId, CancellationToken.None), cancellationToken);

    public Task<OperationGroup> CompleteGroupAsync(CompleteOperationGroupRequest request, CancellationToken cancellationToken = default) =>
        WriteAsync(() => inner.CompleteGroupAsync(request, cancellationToken), x => inner.GetGroupAsync(x.OperationGroupId, CancellationToken.None), cancellationToken);

    public Task<OperationItem?> RecordRetryDispatchAsync(
        string operationItemId, DateTimeOffset attemptedAtUtc, CancellationToken cancellationToken = default) =>
        WriteAsync(
            () => inner.RecordRetryDispatchAsync(operationItemId, attemptedAtUtc, cancellationToken),
            _ => inner.GetItemAsync(operationItemId, CancellationToken.None),
            cancellationToken);

    public Task<OperationGroup?> GetGroupAsync(string operationGroupId, CancellationToken cancellationToken = default) =>
        inner.GetGroupAsync(operationGroupId, cancellationToken);

    public Task<OperationItem?> GetItemAsync(string operationItemId, CancellationToken cancellationToken = default) =>
        inner.GetItemAsync(operationItemId, cancellationToken);

    public Task<IReadOnlyList<OperationItem>> GetItemsByGroupAsync(string operationGroupId, CancellationToken cancellationToken = default) =>
        inner.GetItemsByGroupAsync(operationGroupId, cancellationToken);

    public Task<IReadOnlyList<OperationGroup>> GetGroupsByRunAsync(string runId, CancellationToken cancellationToken = default) =>
        inner.GetGroupsByRunAsync(runId, cancellationToken);

    public Task<OperationItemPage> QueryItemsByGroupAsync(
        string operationGroupId, OperationItemQuery query, CancellationToken cancellationToken = default) =>
        inner.QueryItemsByGroupAsync(operationGroupId, query, cancellationToken);

    public Task<OperationItemizationRunSummary> GetRunSummaryAsync(string runId, CancellationToken cancellationToken = default) =>
        inner.GetRunSummaryAsync(runId, cancellationToken);

    private Task<T> WriteAsync<T>(Func<Task<T>> write, Func<T, Task<T?>> readBack, CancellationToken cancellationToken)
        where T : class?
    {
        if (current.Scope?.Claim is not { } claim || !db.Database.IsRelational())
            return write();

        T? written = null;
        return db.Database.CreateExecutionStrategy().ExecuteAsync(
            claim,
            (_, _, token) => SqlContact.TalkAsync(async () =>
            {
                db.ChangeTracker.Clear();
                written = null;
                await using var tx = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
                if (!await StartClaimSql.HoldAsync(db, claim, token).ConfigureAwait(false))
                    throw new StartClaimLostException(claim.RunId);
                var result = await write().ConfigureAwait(false);
                written = result;
                await SqlContact.CommitAsync(tx.CommitAsync, token).ConfigureAwait(false);
                return result;
            }),
            // The connection can fail after the commit reached the server. Look before writing the same thing twice.
            (_, _, _) => SqlContact.TalkAsync(async () =>
            {
                var saved = written is not null && written.Equals(await readBack(written).ConfigureAwait(false));
                return new ExecutionResult<T>(saved, saved ? written! : default!);
            }),
            cancellationToken);
    }
}

public static class ClaimedStepServiceCollectionExtensions
{
    /// <summary>
    /// Ties what a step saves to its claim. Call after the platform event and operation item stores are registered: it replaces both.
    /// </summary>
    public static IServiceCollection AddClaimedStepExecution(this IServiceCollection services)
    {
        services.AddScoped<CurrentStep>();
        services.AddScoped<SqlPlatformEventStore>();
        services.AddScoped<IPlatformEventStore, StepPlatformEventStore>();
        services.AddScoped<SqlOperationItemStore>();
        services.AddScoped<IOperationItemStore, ClaimedOperationItemStore>();
        return services;
    }
}
