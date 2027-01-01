using System.Globalization;
using System.Text.Json;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Domain.Operations;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.PlatformSettings;

/// <summary>Every step and operation of a module gets an advanced setting for its time limit, without the module declaring one.</summary>
public sealed class StepTimeLimitSettingsTests
{
    private static readonly TimeSpan TwoHours = TimeSpan.FromHours(2);

    [Fact]
    public void Each_step_and_operation_has_one_that_starts_at_the_authors_limit()
    {
        var settings = StepTimeLimitSettings.For([new TestModule("Test.A", ["Load", "Save"])]);

        settings.Select(s => (s.Key, s.DefaultValue)).Should().Equal(
            ("timeLimit:workflow:Test.A.Flow:Load", TwoHours),
            ("timeLimit:workflow:Test.A.Flow:Save", ""),
            ("timeLimit:operation:Test.A.Act", ""));
        settings.Should().OnlyContain(s => s.IsAdvanced && s.ModuleId == "Test.A" && !s.RequiresRestart && !s.IsSensitive);
        settings.Should().OnlyContain(s => s.AllowedValueScopes.SequenceEqual(new[] { PlatformSettingValueScopeKind.Integration }));
    }

    [Theory]
    [InlineData("00:00:01", true)]
    [InlineData("7.00:00:00", true)]
    [InlineData("00:00:00", false)]
    [InlineData("-00:01:00", false)]
    [InlineData("7.00:00:01", false)]
    [InlineData("30", false)]
    public void Only_a_length_of_time_above_zero_and_up_to_a_week_is_accepted(string typed, bool accepted)
    {
        var setting = StepTimeLimitSettings.For([new TestModule("Test.A", ["Load"])])[0];

        var read = () => PlatformSettingsValueCodec.ParseFromInput(setting, typed);

        if (accepted)
            read.Should().NotThrow();
        else
            read.Should().Throw<ArgumentException>();
    }

    /// <summary>A key is a column of 128 characters and a part of an address.</summary>
    [Fact]
    public void A_name_that_does_not_fit_gets_a_short_key_of_its_own()
    {
        string[] steps = ["Load / check", "Load ? check", "a:b", new string('x', 200), new string('x', 201)];

        var keys = steps.Select(s => StepTimeLimitSettings.KeyOfStep("Test.Flow", s)).ToList();

        keys.Should().OnlyHaveUniqueItems().And.OnlyContain(k => k.Length <= 128 && k == Uri.UnescapeDataString(k) && !k.Contains('/') && !k.Contains(' '));
        StepTimeLimitSettings.KeyOfStep("Test.Flow:a", "b").Should().NotBe(StepTimeLimitSettings.KeyOfStep("Test.Flow", "a:b"));
        StepTimeLimitSettings.KeyOfStep("Test.Flow", steps[0]).Should().Be(keys[0], "a saved value must be found again");
    }

    /// <summary>The console reads the description from the answer of the API. One that it refuses leaves the whole page empty.</summary>
    [Fact]
    public void Their_descriptions_can_be_sent_to_the_console()
    {
        var sent = StepTimeLimitSettings.For([new TestModule("Test.A", ["Load", "Load / check"])]).Select(s => s.Input!).ToList();

        sent.Should().HaveCount(3).And.NotContainNulls();
        foreach (var input in sent)
            JsonSerializer.Deserialize<InputField>(JsonSerializer.Serialize(input)).Should().BeEquivalentTo(input);
    }

    [Fact]
    public void A_module_cannot_declare_a_setting_with_such_a_name() =>
        InputSpecification.For<Impostor>().Faults.Should().NotBeEmpty();

    /// <summary>SQL Server would keep one value for both, so a host says so when it starts.</summary>
    [Fact]
    public void Names_that_differ_only_in_capital_letters_are_refused_with_their_owner()
    {
        var settings = () => StepTimeLimitSettings.For([new TestModule("Test.A", ["Load", "load"])]);

        settings.Should().Throw<InvalidOperationException>().WithMessage("*step Load*Test.A*step load*Test.A*Rename*");
    }

    /// <summary>The settings page of the integration could not be shown otherwise, so a host says so when it starts.</summary>
    [Theory]
    [InlineData("00:00:00.5", false)]
    [InlineData("00:00:01", true)]
    [InlineData("7.00:00:00", true)]
    [InlineData("10.00:00:00", false)]
    public void An_authors_limit_that_no_operator_could_set_is_refused_with_its_owner(string limit, bool accepted)
    {
        var settings = () => StepTimeLimitSettings.For([new TestModule("Test.A", ["Load"], TimeSpan.Parse(limit, CultureInfo.InvariantCulture))]);

        if (accepted)
            settings.Should().NotThrow();
        else
            settings.Should().Throw<InvalidOperationException>().WithMessage("*between 1 second and 7 days*step Load*Test.A*");
    }

    [Fact]
    public void They_stand_beside_the_settings_of_the_modules()
    {
        var configurations = new IntegrationConfigurationRegistry(
            [new ModuleIntegrationConfigurationBinding("Test.A", IntegrationConfiguration.Empty.WithSettings<Own>())]);

        var registry = new CompositeIntegrationSettingDefinitionRegistry(
            new IntegrationSettingDefinitionRegistry(), configurations, [new TestModule("Test.A", ["Load"]), new TestModule("Test.B", ["Load"])]);

        registry.GetAll().Where(s => s.AppliesTo("Test.A")).Select(s => s.Key).Should().Equal(
            "test.own", "timeLimit:workflow:Test.A.Flow:Load", "timeLimit:operation:Test.A.Act");
        registry.TryGet("test.own")!.IsAdvanced.Should().BeFalse();
    }

    private sealed class Own
    {
        [Input(Name = "test.own")] public string? Value { get; init; }
    }

    private sealed class Impostor
    {
        [Input(Name = "timeLimit:operation:Test.A.Act")] public TimeSpan? Value { get; init; }
    }

    private sealed class TestModule(string id, string[] steps, TimeSpan? limit = null) : IModule, IOperationDefinitionProvider
    {
        public ModuleManifest GetManifest() => new(id, id, "1.0.0", "");

        public IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(CancellationToken cancellationToken = default) =>
            new[]
            {
                new WorkflowDefinition(new WorkflowDefinitionId(id + ".Flow"), "Flow", id, steps)
                {
                    StepTimeLimits = new Dictionary<string, TimeSpan> { ["Load"] = limit ?? TwoHours }
                }
            }.ToAsyncEnumerable();

        public IAsyncEnumerable<OperationDefinition> GetOperationsAsync(CancellationToken cancellationToken = default) =>
            new[] { new OperationDefinition(new OperationId(id + ".Act"), "Act", id, OperationCategory.Command, null, []) }.ToAsyncEnumerable();
    }
}
