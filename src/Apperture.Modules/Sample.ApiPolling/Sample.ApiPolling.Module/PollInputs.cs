using Apperture.Shared.Kernel.Inputs;
using Sample.ApiPolling.Contracts;

namespace Sample.ApiPolling;

/// <summary>What the Poll directory snapshot procedure asks for, and what the retry of one record passes to it.</summary>
[InputSpec("Sample.ApiPolling.poll")]
public sealed class PollInputs
{
    [Input(Label = "Snapshot id", Help = "The sample directory snapshot to poll.")]
    [InputChoices(
        ApiPollingSnapshotIds.SnapshotInitial,
        ApiPollingSnapshotIds.SnapshotChanges,
        ApiPollingSnapshotIds.SnapshotErrors,
        ApiPollingSnapshotIds.SnapshotDeletions,
        ApiPollingSnapshotIds.SnapshotEmpty)]
    public string SnapshotId { get; init; } = "";

    [Input(Help = "Forgets what earlier polls of this integration saw, so every record counts as new.")]
    public bool ResetState { get; init; }

    [Input(Help = "When on, any failed record makes the whole sync fail.")]
    [FromSetting(typeof(ApiPollingSettings), nameof(ApiPollingSettings.StrictModeDefault))]
    public bool StrictMode { get; init; } = ApiPollingSettingDefaults.StrictModeDefault;

    [Input(Help = "When on, the sync stops at the first failed record and skips the rest.")]
    [FromSetting(typeof(ApiPollingSettings), nameof(ApiPollingSettings.FailOnRecordError))]
    public bool FailOnRecordError { get; init; } = ApiPollingSettingDefaults.FailOnRecordError;

    [Input(Help = "When on, records that the directory marks as deleted are polled too.")]
    [FromSetting(typeof(ApiPollingSettings), nameof(ApiPollingSettings.IncludeDeleted))]
    public bool IncludeDeleted { get; init; } = ApiPollingSettingDefaults.IncludeDeleted;

    [Input(Help = "How many records to ask for at a time.")]
    [InputRange(Min = "1")]
    [FromSetting(typeof(ApiPollingSettings), nameof(ApiPollingSettings.PageSize))]
    public int PageSize { get; init; } = ApiPollingSettingDefaults.PageSize;

    [Input(Label = "Most records per sync", Help = "Records after this number are skipped.")]
    [InputRange(Min = "1")]
    [FromSetting(typeof(ApiPollingSettings), nameof(ApiPollingSettings.MaxRecordsPerSync))]
    public int MaxRecordsPerSync { get; init; } = ApiPollingSettingDefaults.MaxRecordsPerSync;

    [Input(PlatformSupplied = true)]
    public bool RetryMode { get; init; }

    [Input(PlatformSupplied = true)]
    public int? RetrySequence { get; init; }

    [Input(PlatformSupplied = true)]
    public string? ParentOperationItemId { get; init; }

    [Input(PlatformSupplied = true)]
    public string? RetryAttemptId { get; init; }
}
