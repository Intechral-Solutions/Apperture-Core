using Apperture.ControlPlane.Security;
using Apperture.Core.Domain.Procedures;
using Apperture.Core.Domain.Workflow;
using Apperture.ModuleSdk;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Integration.Testing;
using Apperture.RuntimeHost.Windows.WorkerHost;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>An input that is linked to a setting: what the link may be, and that a faulty one stops both hosts.</summary>
public sealed class InputFromSettingTests
{
    [Fact]
    public void An_input_without_a_default_takes_that_of_its_setting_and_is_then_not_required()
    {
        var field = InputSpecification.For<WithoutDefault>().Fields.Single();

        field.FromSetting.Should().Be("test.max");
        field.Default.Should().Be(10L);
        field.Required.Should().BeFalse();
    }

    [Fact]
    public void The_link_survives_json()
    {
        var read = InputSpecification.FromJson(InputSpecification.For<Sound>().ToJson());

        read.Find("max")!.FromSetting.Should().Be("test.max");
    }

    public static TheoryData<Type, string> Faults => new()
    {
        { typeof(UnknownProperty), "Missing" },
        { typeof(OtherType), "'test.max', which has another type" },
        { typeof(Secret), "'test.password', which is a secret" },
        { typeof(Narrower), "'test.max', which allows values that the input refuses" },
        { typeof(LowerLimit), "'test.max', which allows values that the input refuses" },
        { typeof(ShorterText), "'test.code', which allows values that the input refuses" },
        { typeof(LongerText), "'test.code', which allows values that the input refuses" },
        { typeof(OtherDefault), "'test.max', but their defaults differ" },
        { typeof(ExtraChoice), "whose choice 'Fast' the input does not have" },
        { typeof(PlatformSupplied), "but Apperture supplies it" },
        { typeof(OtherModulesSetting), "'other.max'" },
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task Each_faulty_link_stops_both_hosts_and_the_test_host_and_is_named(Type inputs, string message)
    {
        var module = new LinkedModule((InputSpecification)typeof(InputSpecification).GetMethod(nameof(InputSpecification.For), Type.EmptyTypes)!
            .MakeGenericMethod(inputs).Invoke(null, null)!);
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<IEnumerable<IModule>>([module]);
        builder.Services.AddWorkerHostStepHandlers();
        using var worker = builder.Build();

        var startWorker = () => worker.StartAsync();
        var startManagement = () => new ServiceCollection().AddKnownModules([module]);
        var testHost = () => IntegrationProcedureTestHost.For(module);

        (await startWorker.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("Test.Linked").And.Contain(message);
        startManagement.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("Test.Linked").And.Contain(message);
        testHost.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(message);
    }

    [Fact]
    public void A_link_without_a_name_is_a_fault()
    {
        var read = () => InputSpecification.FromJson(InputSpecification.For<Sound>().ToJson().Replace("test.max", " ", StringComparison.Ordinal));

        read.Should().Throw<InputSpecificationException>().WithMessage("*from a setting without a name*");
    }

    [Fact]
    public void A_sound_link_starts()
    {
        var start = () => IntegrationConfigurationValidator.ThrowIfInvalid([new LinkedModule(InputSpecification.For<Sound>())]);

        start.Should().NotThrow();
    }

    private enum Speed
    {
        Slow,
        Fast,
    }

    private enum SlowOnly
    {
        Slow,
    }

    private sealed class Settings
    {
        [Input(Name = "test.max")]
        [InputRange(Min = "1", Max = "100")]
        public int Max { get; init; } = 10;

        [Input(Name = "test.password")]
        public SecretInput? Password { get; init; }

        [Input(Name = "test.code")]
        [InputLength(20, Min = 2)]
        public string Code { get; init; } = "abcde";

        [Input(Name = "test.speed")]
        public Speed Speed { get; init; } = Speed.Slow;
    }

    private sealed class OtherSettings
    {
        [Input(Name = "other.max")]
        public int Max { get; init; } = 10;
    }

    private sealed class Sound
    {
        [FromSetting(typeof(Settings), nameof(Settings.Max))]
        [InputRange(Min = "1", Max = "100")]
        public int Max { get; init; } = 10;
    }

    private sealed class WithoutDefault
    {
        [FromSetting(typeof(Settings), nameof(Settings.Max))]
        public int? Max { get; init; }
    }

    private sealed class UnknownProperty
    {
        [FromSetting(typeof(Settings), "Missing")]
        public int Max { get; init; } = 10;
    }

    private sealed class OtherType
    {
        [FromSetting(typeof(Settings), nameof(Settings.Max))]
        public string? Max { get; init; }
    }

    private sealed class Secret
    {
        [FromSetting(typeof(Settings), nameof(Settings.Password))]
        public string? Password { get; init; }
    }

    private sealed class Narrower
    {
        [FromSetting(typeof(Settings), nameof(Settings.Max))]
        [InputRange(Min = "1", Max = "50")]
        public int Max { get; init; } = 10;
    }

    private sealed class LowerLimit
    {
        [FromSetting(typeof(Settings), nameof(Settings.Max))]
        [InputRange(Min = "5", Max = "100")]
        public int Max { get; init; } = 10;
    }

    private sealed class ShorterText
    {
        [FromSetting(typeof(Settings), nameof(Settings.Code))]
        [InputLength(10)]
        public string Code { get; init; } = "abcde";
    }

    private sealed class LongerText
    {
        [FromSetting(typeof(Settings), nameof(Settings.Code))]
        [InputLength(20, Min = 5)]
        public string Code { get; init; } = "abcde";
    }

    private sealed class OtherDefault
    {
        [FromSetting(typeof(Settings), nameof(Settings.Max))]
        public int Max { get; init; } = 11;
    }

    private sealed class ExtraChoice
    {
        [FromSetting(typeof(Settings), nameof(Settings.Speed))]
        public SlowOnly Speed { get; init; } = SlowOnly.Slow;
    }

    private sealed class PlatformSupplied
    {
        [Input(PlatformSupplied = true)]
        [FromSetting(typeof(Settings), nameof(Settings.Max))]
        public int Max { get; init; } = 10;
    }

    private sealed class OtherModulesSetting
    {
        [FromSetting(typeof(OtherSettings), nameof(OtherSettings.Max))]
        public int Max { get; init; } = 10;
    }

    private sealed class LinkedModule(InputSpecification inputs) : ModuleBase, IIntegrationConfigurationContributor
    {
        public override ModuleManifest GetManifest() => new("Test.Linked", "Linked", "1.0.0", "Test module")
        {
            Procedures = [new ModuleProcedureDeclaration("Test.Linked.procedures.run", "Run", null, null, ProcedureLaunchKind.Workflow, "Test.Linked.Flow", inputs)],
        };

        public override async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public IntegrationConfiguration GetIntegrationConfiguration() => IntegrationConfiguration.Empty.WithSettings<Settings>();
    }
}
