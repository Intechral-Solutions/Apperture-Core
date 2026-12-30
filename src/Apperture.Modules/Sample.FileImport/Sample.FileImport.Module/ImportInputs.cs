using Apperture.Shared.Kernel.Inputs;
using Sample.FileImport.Contracts;

namespace Sample.FileImport;

/// <summary>What the Import customers procedure asks for, and what the retry of one row passes to it.</summary>
[InputSpec("Sample.FileImport.import")]
public sealed class ImportInputs
{
    [Input(Label = "Fixture id", Help = "The sample file to import.")]
    [InputChoices(
        FileImportFixtureIds.CustomersValid,
        FileImportFixtureIds.CustomersMixed,
        FileImportFixtureIds.CustomersInvalidStructure,
        FileImportFixtureIds.CustomersAllBad)]
    public string FixtureId { get; init; } = "";

    [Input(Help = "When on, any failed row makes the whole import fail.")]
    [FromSetting(typeof(FileImportSettings), nameof(FileImportSettings.StrictModeDefault))]
    public bool StrictMode { get; init; } = FileImportSettingDefaults.StrictModeDefault;

    [Input(Help = "When on, the import stops at the first failed row and skips the rest.")]
    [FromSetting(typeof(FileImportSettings), nameof(FileImportSettings.FailOnFirstError))]
    public bool FailOnFirstError { get; init; } = FileImportSettingDefaults.FailOnFirstError;

    [Input(Label = "Most rows per import", Help = "Rows after this number are skipped.")]
    [InputRange(Min = "1")]
    [FromSetting(typeof(FileImportSettings), nameof(FileImportSettings.MaxRowsPerImport))]
    public int MaxRowsPerImport { get; init; } = FileImportSettingDefaults.MaxRowsPerImport;

    [Input(PlatformSupplied = true)]
    public bool RetryMode { get; init; }

    [Input(PlatformSupplied = true)]
    public int? RetryRowNumber { get; init; }

    [Input(PlatformSupplied = true)]
    public string? ParentOperationItemId { get; init; }

    [Input(PlatformSupplied = true)]
    public string? RetryAttemptId { get; init; }
}
