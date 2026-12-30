using System.Text.RegularExpressions;
using Apperture.UnitTests.Audit;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>
/// Input descriptions and saved launch values are read in one place, <c>Apperture.Shared.Kernel/Inputs</c>. A second reader could
/// accept a value that the first one refuses, which is how a typed name once failed to reach its step.
/// </summary>
public sealed class SingleInputReaderSourceGuardTests
{
    private const string Home = "Apperture.Shared/Apperture.Shared.Kernel/Inputs/";

    private static readonly Regex FieldListReader = new(@"""fields""");
    private static readonly Regex JsonReader = new(@"JsonSerializer\s*\.\s*Deserialize|JsonDocument\s*\.\s*Parse|JsonNode\s*\.\s*Parse");
    private static readonly Regex StepParameters = new(@"IReadOnlyDictionary<string,\s*object\?>\??\s+(\w+)");

    [Fact]
    public void Nothing_else_reads_input_descriptions_or_saved_values()
    {
        RepositorySource.Production.Should().Contain(f => f.RelativePath.StartsWith(Home), "the guard must see the reader it protects");

        RepositorySource.Production
            .Where(f => !f.RelativePath.StartsWith(Home) && IsSecondReader(f.Code))
            .Select(f => f.RelativePath)
            .Should().BeEmpty();
    }

    [Fact]
    public void Module_steps_read_their_inputs_as_a_class()
    {
        var modules = RepositorySource.Production.Where(f => f.RelativePath.StartsWith("Apperture.Modules/")).ToList();
        modules.Should().Contain(f => f.Code.Contains("ReadInputs<"));

        modules.Where(f => LooksUpByName(f.Code)).Select(f => f.RelativePath).Should().BeEmpty();
    }

    /// <summary>The secret inventory looks for references inside saved rows. It gives no value to a step or a page.</summary>
    private static readonly string[] MayParseSavedSettings =
        ["Apperture.ControlPlane/Apperture.ControlPlane.Security/SecretReferenceReader.cs"];

    [Fact]
    public void Saved_settings_are_read_in_one_place_and_modules_only_see_them_as_a_class()
    {
        RepositorySource.Production
            .Where(f => ParsesSavedSetting(f.Code) && !MayParseSavedSettings.Contains(f.RelativePath))
            .Select(f => f.RelativePath)
            .Should().BeEmpty("PlatformSettingsValueCodec reads saved settings, with the rules in Inputs");

        var modules = RepositorySource.Production.Where(f => f.RelativePath.StartsWith("Apperture.Modules/")).ToList();
        modules.Should().Contain(f => f.Code.Contains("ReadSettingsAsync<"));
        modules.Where(f => f.Mentions("IIntegrationSettingsResolver") || f.Mentions("IPlatformSettingValueRepository") || f.Mentions("PlatformSettingsValueCodec"))
            .Select(f => f.RelativePath).Should().BeEmpty();
    }

    [Theory]
    [InlineData("JsonDocument.Parse(row.ValueJson)", true)]
    [InlineData("JsonSerializer.Deserialize<string>(row.ValueJson)", true)]
    [InlineData("PlatformSettingsValueCodec.ReadStored(def, row.ValueJson)", false)]
    public void Self_test_a_second_setting_reader_is_recognised(string code, bool caught) => ParsesSavedSetting(code).Should().Be(caught);

    [Theory]
    [InlineData("root.TryGetProperty(\"fields\", out var fields)", true)]
    [InlineData("JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(request.ParametersJson)", true)]
    [InlineData("JsonDocument.Parse(row.ParametersJson)", true)]
    [InlineData("row.ParametersJson = JsonSerializer.Serialize(values)", false)]
    [InlineData("JsonDocument.Parse(row.SummaryJson)", false)]
    public void Self_test_a_second_reader_is_recognised(string code, bool caught) => IsSecondReader(code).Should().Be(caught);

    [Theory]
    [InlineData("Run(IReadOnlyDictionary<string, object?> parameters) => parameters.TryGetValue(\"name\", out var name);", true)]
    [InlineData("Run(IReadOnlyDictionary<string, object?> values) => values[\"name\"];", true)]
    [InlineData("Run(IReadOnlyDictionary<string, object?>? p) => p?.ContainsKey(\"name\");", true)]
    [InlineData("Run(IReadOnlyDictionary<string, object?> parameters) => parameters.ReadInputs<GreetInputs>();", false)]
    public void Self_test_a_lookup_by_name_is_recognised(string code, bool caught) => LooksUpByName(code).Should().Be(caught);

    private static bool IsSecondReader(string code) =>
        FieldListReader.IsMatch(code) || (code.Contains("ParametersJson") && JsonReader.IsMatch(code));

    private static bool ParsesSavedSetting(string code) => Regex.IsMatch(code, @"\bValueJson\b") && JsonReader.IsMatch(code);

    private static bool LooksUpByName(string code) =>
        StepParameters.Matches(code).Select(m => m.Groups[1].Value).Distinct()
            .Any(name => Regex.IsMatch(code, $@"\b{name}\??(\[|\.(TryGetValue|ContainsKey|GetValueOrDefault)\b)"));
}
