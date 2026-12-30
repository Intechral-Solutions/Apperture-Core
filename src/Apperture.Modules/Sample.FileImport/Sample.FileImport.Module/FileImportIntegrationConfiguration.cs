using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;
using Sample.FileImport.Contracts;

namespace Sample.FileImport;

/// <summary>What is saved for each File Import integration.</summary>
[InputSpec("Sample.FileImport.settings")]
public sealed class FileImportSettings
{
    [Input(
        Name = FileImportSettingKeys.StrictModeDefault,
        Label = "Strict mode default",
        Help = "When on, any failed row makes the whole import fail. Not used yet: a run uses the value entered when it starts.")]
    public bool StrictModeDefault { get; init; } = FileImportSettingDefaults.StrictModeDefault;

    [Input(
        Name = FileImportSettingKeys.MaxRowsPerImport,
        Label = "Most rows per import",
        Help = "Rows after this number are skipped. Not used yet: a run uses the value entered when it starts.")]
    [InputRange(Min = "1")]
    public int MaxRowsPerImport { get; init; } = FileImportSettingDefaults.MaxRowsPerImport;

    [Input(
        Name = FileImportSettingKeys.FailOnFirstError,
        Label = "Fail on first error",
        Help = "When on, the import stops at the first failed row and skips the rest. Not used yet: a run uses the value entered when it starts.")]
    public bool FailOnFirstError { get; init; } = FileImportSettingDefaults.FailOnFirstError;
}

internal static class FileImportIntegrationConfiguration
{
    internal static IntegrationConfiguration Create() => IntegrationConfiguration.Empty.WithSettings<FileImportSettings>();
}
