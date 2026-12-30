using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;
using Sample.ApiPolling.Contracts;

namespace Sample.ApiPolling;

/// <summary>What is saved for each API Polling integration.</summary>
[InputSpec("Sample.ApiPolling.settings")]
public sealed class ApiPollingSettings
{
    [Input(
        Name = ApiPollingSettingKeys.PageSize,
        Label = "Page size",
        Help = "How many records to ask for at a time. Not used yet: a run uses the value entered when it starts.")]
    [InputRange(Min = "1")]
    public int PageSize { get; init; } = ApiPollingSettingDefaults.PageSize;

    [Input(
        Name = ApiPollingSettingKeys.MaxRecordsPerSync,
        Label = "Most records per sync",
        Help = "Records after this number are skipped. Not used yet: a run uses the value entered when it starts.")]
    [InputRange(Min = "1")]
    public int MaxRecordsPerSync { get; init; } = ApiPollingSettingDefaults.MaxRecordsPerSync;

    [Input(
        Name = ApiPollingSettingKeys.IncludeDeleted,
        Label = "Include deleted",
        Help = "When on, records that the directory marks as deleted are polled too. Not used yet: a run uses the value entered when it starts.")]
    public bool IncludeDeleted { get; init; } = ApiPollingSettingDefaults.IncludeDeleted;

    [Input(
        Name = ApiPollingSettingKeys.FailOnRecordError,
        Label = "Fail on record error",
        Help = "When on, the sync stops at the first failed record and skips the rest. Not used yet: a run uses the value entered when it starts.")]
    public bool FailOnRecordError { get; init; } = ApiPollingSettingDefaults.FailOnRecordError;

    [Input(
        Name = ApiPollingSettingKeys.StrictModeDefault,
        Label = "Strict mode default",
        Help = "When on, any failed record makes the whole sync fail. Not used yet: a run uses the value entered when it starts.")]
    public bool StrictModeDefault { get; init; } = ApiPollingSettingDefaults.StrictModeDefault;
}

/// <summary>The connections each API Polling integration needs.</summary>
public sealed class ApiPollingConnections
{
    [Connection(
        Name = ApiPollingConnectionKeys.DirectoryApi,
        Label = "Directory API",
        Help = "The sample directory that is polled for account records.",
        Kind = ConnectionCapabilityKinds.HttpApi,
        Verification = ConnectionVerificationExpectation.UnsupportedOk)]
    public required ISampleDirectoryApiClient DirectoryApi { get; init; }
}

internal static class ApiPollingIntegrationConfiguration
{
    internal static IntegrationConfiguration Create() => IntegrationConfiguration.Empty
        .WithSettings<ApiPollingSettings>()
        .WithConnections<ApiPollingConnections>()
        .ForProcedure("Sample.ApiPolling.procedures.poll", needs => needs.Connection<ApiPollingConnections>(c => c.DirectoryApi));
}
