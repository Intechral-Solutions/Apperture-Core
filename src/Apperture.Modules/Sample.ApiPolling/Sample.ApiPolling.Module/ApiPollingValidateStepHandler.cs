using Apperture.Core.Application.Execution;
using Apperture.Shared.Kernel.Inputs;
using Sample.ApiPolling.Contracts;

namespace Sample.ApiPolling;

public sealed class ApiPollingValidateStepHandler : IStepHandler
{
    public ValueTask<object?> ExecuteAsync(
        IStepExecutionContext context,
        IReadOnlyDictionary<string, object?> parameters,
        CancellationToken cancellationToken = default)
    {
        _ = context;
        _ = cancellationToken;

        var inputs = parameters.ReadInputs<PollInputs>();
        var snapshotId = inputs.SnapshotId;
        if (string.IsNullOrWhiteSpace(snapshotId))
        {
            throw OperatorExecutionResult.FailSummaryOnly(
                "Sample.ApiPolling requires procedure parameter snapshotId.");
        }

        if (!ApiPollingSnapshotIds.IsKnown(snapshotId))
        {
            throw OperatorExecutionResult.FailSummaryOnly(
                $"Unknown snapshot id '{snapshotId}'. Known: {string.Join(", ", ApiPollingSnapshotIds.All)}.");
        }

        var retryMode = inputs.RetryMode;
        if (retryMode)
        {
            var sequence = inputs.RetrySequence;
            if (sequence is null or < 1)
            {
                throw OperatorExecutionResult.FailSummaryOnly(
                    "ApiPolling retry mode requires retrySequence >= 1.");
            }

            if (string.IsNullOrWhiteSpace(inputs.ParentOperationItemId))
            {
                throw OperatorExecutionResult.FailSummaryOnly(
                    "ApiPolling retry mode requires parentOperationItemId.");
            }

            if (string.IsNullOrWhiteSpace(inputs.RetryAttemptId))
            {
                throw OperatorExecutionResult.FailSummaryOnly(
                    "ApiPolling retry mode requires retryAttemptId.");
            }
        }

        var pageSize = inputs.PageSize;
        var maxRecords = inputs.MaxRecordsPerSync;
        if (pageSize <= 0)
            throw OperatorExecutionResult.FailSummaryOnly("pageSize must be greater than zero.");
        if (maxRecords <= 0)
            throw OperatorExecutionResult.FailSummaryOnly("maxRecordsPerSync must be greater than zero.");

        return ValueTask.FromResult<object?>(
            OperatorExecutionResult.SuccessSummaryOnly(new
            {
                step = "Validate",
                snapshotId = snapshotId.Trim(),
                retryMode,
                resetState = inputs.ResetState,
                strictMode = inputs.StrictMode,
                failOnRecordError = inputs.FailOnRecordError,
                includeDeleted = inputs.IncludeDeleted,
                pageSize,
                maxRecordsPerSync = maxRecords,
            }));
    }
}
