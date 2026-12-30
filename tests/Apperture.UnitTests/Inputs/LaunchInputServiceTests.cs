using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Procedures;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Sample.FileImport;
using Sample.FileImport.Contracts;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>One rule for every way to start a run: what was given, else the saved setting, else the default.</summary>
public sealed class LaunchInputServiceTests
{
    private const string Rows = "maxRowsPerImport";
    private static readonly LaunchTarget Import = new(ProcedureLaunchKind.Workflow, "Sample.FileImport.Import", "Sample.FileImport.procedures.import");

    /// <summary>The same table for a person and for a schedule.</summary>
    [Theory]
    [InlineData(InputSources.Entered, 5, 7, 5, InputSources.Entered)]
    [InlineData(InputSources.Schedule, 5, 7, 5, InputSources.Schedule)]
    [InlineData(InputSources.Entered, null, 7, 7, InputSources.Setting)]
    [InlineData(InputSources.Schedule, null, 7, 7, InputSources.Setting)]
    [InlineData(InputSources.Entered, null, null, 1000, InputSources.Default)]
    [InlineData(InputSources.Schedule, null, null, 1000, InputSources.Default)]
    [InlineData(InputSources.Entered, 1000, 7, 1000, InputSources.Entered)]
    public async Task Given_beats_setting_and_setting_beats_default(string origin, int? given, int? saved, long expected, string source)
    {
        var settings = new SavedTestSettings();
        if (saved is not null)
            settings.With(FileImportSettingKeys.MaxRowsPerImport, saved);
        var values = new Dictionary<string, object?> { ["fixtureId"] = FileImportFixtureIds.CustomersValid };
        if (given is not null)
            values[Rows] = given;

        var result = await For(settings).ResolveAsync(Import, "int-1", values, origin);

        result.Message.Should().BeEmpty();
        result.Values[Rows].Should().Be(expected);
        result.Sources[Rows].Should().Be(source);
        result.Sources["fixtureId"].Should().Be(origin);
        result.Sources.Keys.Should().BeEquivalentTo(result.Values.Keys, "every value has a source");
    }

    [Fact]
    public async Task A_default_that_the_settings_page_shows_is_not_called_a_saved_setting()
    {
        var settings = new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, 1000, PlatformSettingValueSource.DefinitionDefault);

        var result = await For(settings).GetStartingValuesAsync(Import, "int-1");

        result.Sources[Rows].Should().Be(InputSources.Default);
    }

    /// <summary>A link to a secret already stops the hosts. This is the second lock: a secret never reaches the saved values of a run.</summary>
    [Fact]
    public async Task A_secret_is_never_read_into_a_run()
    {
        var settings = new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, 7, isSensitive: true);

        var result = await For(settings).ResolveAsync(Import, "int-1", Fixture(), InputSources.Entered);

        result.Values[Rows].Should().Be(1000L);
        result.Sources[Rows].Should().Be(InputSources.Default);
    }

    [Fact]
    public async Task A_saved_value_that_cannot_be_used_is_named_and_never_replaced_by_the_default()
    {
        var settings = new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, "many", problem: "It is not a number.");

        var withoutValue = await For(settings).ResolveAsync(Import, "int-1", Fixture(), InputSources.Entered);
        var withValue = await For(settings).ResolveAsync(Import, "int-1", Fixture((Rows, 3)), InputSources.Entered);

        withoutValue.Problems.Should().ContainSingle().Which.Field.Should().Be(Rows);
        withoutValue.Message.Should().Contain(FileImportSettingKeys.MaxRowsPerImport);
        withoutValue.Values.Should().NotContainKey(Rows);
        withValue.IsValid.Should().BeTrue("an entered value does not need the setting");
    }

    [Fact]
    public async Task A_saved_value_outside_the_limits_is_refused()
    {
        var settings = new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, 0);

        (await For(settings).ResolveAsync(Import, "int-1", Fixture(), InputSources.Entered)).Problems.Should().ContainSingle().Which.Field.Should().Be(Rows);
    }

    [Fact]
    public async Task A_form_opens_with_the_setting_and_a_missing_answer_is_not_a_problem_yet()
    {
        var settings = new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, 7);

        var result = await For(settings).GetStartingValuesAsync(Import, "int-1");

        result.IsValid.Should().BeTrue();
        result.Values[Rows].Should().Be(7L);
        result.Values.Should().NotContainKey("fixtureId");
    }

    [Fact]
    public async Task A_repeated_run_keeps_its_values_and_their_sources_when_the_setting_has_changed()
    {
        var saved = Fixture((Rows, 7), ("strictMode", true));
        var sources = new Dictionary<string, string> { ["fixtureId"] = InputSources.Schedule, [Rows] = InputSources.Setting };

        var result = await For(new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, 99)).RepeatAsync(Import, saved, sources);

        result.Values[Rows].Should().Be(7L);
        result.Sources[Rows].Should().Be(InputSources.Setting);
        result.Sources["fixtureId"].Should().Be(InputSources.Schedule);
        result.Sources.Should().NotContainKey("strictMode", "its source was never saved, and entered would be a guess");
        result.Sources["failOnFirstError"].Should().Be(InputSources.Default);
    }

    [Fact]
    public async Task A_run_that_Apperture_starts_ignores_settings()
    {
        var settings = new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, 7);

        var result = await For(settings).ResolvePlatformStartAsync(Import, Fixture(("retryMode", true)));

        result.Values[Rows].Should().Be(1000L);
        result.Sources["retryMode"].Should().Be(InputSources.Apperture);
    }

    [Fact]
    public async Task A_start_without_a_procedure_uses_no_setting()
    {
        var settings = new SavedTestSettings().With(FileImportSettingKeys.MaxRowsPerImport, 7);

        var result = await For(settings).ResolveAsync(Import with { ProcedureId = null }, "int-1", Fixture(), InputSources.Entered);

        result.Values.Should().BeEquivalentTo(Fixture());
        result.Sources.Should().BeEquivalentTo(new Dictionary<string, string> { ["fixtureId"] = InputSources.Entered });
    }

    private static ILaunchInputService For(SavedTestSettings settings) => TestLaunchInputs.For(settings, new FileImportModule());

    private static Dictionary<string, object?> Fixture(params (string Name, object? Value)[] more)
    {
        var values = more.ToDictionary(v => v.Name, v => v.Value);
        values["fixtureId"] = FileImportFixtureIds.CustomersValid;
        return values;
    }
}
