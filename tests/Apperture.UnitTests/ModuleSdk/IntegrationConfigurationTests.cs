using System.Data;
using Apperture.ControlPlane.Security;
using Apperture.ModuleSdk;
using Apperture.ModuleSdk.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Integration.Testing;
using Apperture.ModuleSdk.Testing;
using Apperture.Core.Domain.Procedures;
using Apperture.RuntimeHost.Windows.WorkerHost;
using Apperture.RuntimePlane.Abstractions;
using Apperture.Shared.Kernel.Inputs;
using Apperture.TestFixtures.UnusedInputFile;
using Apperture.UnitTests.Inputs;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Apperture.UnitTests.ModuleSdk;

/// <summary>What a module writes to describe its settings and connections, and what stops a host when it is wrong.</summary>
public sealed class IntegrationConfigurationTests
{
    [Fact]
    public void Classes_become_settings_connections_and_needs()
    {
        var configuration = Sound();

        configuration.Faults.Should().BeEmpty();
        configuration.Settings.Fields.Select(f => (f.Name, f.Type, f.Required)).Should().Equal(
            ("test.folder", InputType.Text, true), ("test.password", InputType.Secret, false));
        configuration.Connections.Should().BeEquivalentTo(
            [
                new ConnectionRequirement
                {
                    Name = "Db", Label = "Database", Help = "Where rows go.", Required = true, ContractType = "System.Data.IDbConnection",
                    Kind = ConnectionCapabilityKinds.RelationalDb, Verification = ConnectionVerificationExpectation.Advisory,
                },
                new ConnectionRequirement { Name = "Archive", Label = "Archive", Required = false, ContractType = "System.IDisposable" },
            ],
            o => o.WithStrictOrdering());
        var needs = configuration.Procedures.Should().ContainSingle().Which;
        needs.ProcedureId.Should().Be("Test.One.procedures.run");
        needs.Settings.Should().Equal("test.folder");
        needs.Connections.Should().Equal("Db");
    }

    /// <summary>One row for each rule: a fault nobody tests could stop being found.</summary>
    public static TheoryData<string, string> Faults() => new()
    {
        { "settings-twice", "The settings are described twice" },
        { "connections-twice", "The connections are described twice" },
        { "duplicate-setting", "Input 'same' is declared more than once" },
        { "secret-default", "Input 'token'" },
        { "platform-supplied", "Setting 'runKey' is marked as supplied by Apperture" },
        { "private-connection", "Connection 'Hidden' cannot be used" },
        { "bad-connection-name", "Connection 'my db' has a name that is not usable" },
        { "duplicate-connection", "Connection 'db' is declared more than once" },
        { "not-a-client", "Connection 'Text' has the type String, which is not a client" },
        { "blank-procedure", "A list of needs does not name its procedure" },
        { "procedure-twice", "The needs of procedure 'Test.One.procedures.run' are listed twice" },
        { "unknown-setting", "needs the setting 'FolderSettings.Folder', which this module does not describe" },
        { "unknown-connection", "needs the connection 'TwoConnections.Database', which this module does not describe" },
        { "not-a-property", "must name each need as one property" },
        { "unknown-procedure", "It lists the needs of procedure 'Test.One.procedures.other', which it does not have" },
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task Each_fault_stops_both_hosts_and_the_test_harness_and_is_named(string fault, string message)
    {
        var module = new ConfiguredModule("Test.One", Faulty(fault));
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddSingleton<IEnumerable<IModule>>([module]);
        builder.Services.AddWorkerHostStepHandlers();
        using var worker = builder.Build();

        var startWorker = () => worker.StartAsync();
        var startManagement = () => new ServiceCollection().AddKnownModules([module]);
        var harness = () => ModuleTestHarness.ForModule(module).Build();
        var procedureHost = () => IntegrationProcedureTestHost.For(module);

        (await startWorker.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("module 'Test.One'").And.Contain(message);
        startManagement.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain("module 'Test.One'").And.Contain(message);
        harness.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(message);
        procedureHost.Should().Throw<InvalidOperationException>().Which.Message.Should().Contain(message);
    }

    [Fact]
    public void Two_modules_cannot_use_the_same_setting_name()
    {
        var validate = () => IntegrationConfigurationValidator.ThrowIfInvalid([new ConfiguredModule("Test.One", Sound()), new ConfiguredModule("Test.Two", Sound("Test.Two"))]);

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("module 'Test.Two': Setting 'test.folder' has the same name as a setting of module 'Test.One'");
    }

    /// <summary>That assembly may serve modules that this host does not have, so only a file without any class is certainly wrong.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_files_beside_a_class_of_another_assembly_are_looked_at_too(bool onlyRows)
    {
        var configuration = onlyRows ? IntegrationConfiguration.Empty.WithSettings<RowsFromElsewhere>() : IntegrationConfiguration.Empty.WithSettings<NarrowedInputs>();

        var validate = () => IntegrationConfigurationValidator.ThrowIfInvalid([new ConfiguredModule("Test.One", configuration)]);

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("assembly 'UnusedInputFile': The input file").And.Contain("misspelt.inputs.json").And.NotContain("narrowed.inputs.json");
    }

    [Fact]
    public void Every_shipped_module_is_sound()
    {
        var validate = () => IntegrationConfigurationValidator.ThrowIfInvalid(ModuleInputStartupTests.ShippedModules());

        validate.Should().NotThrow();
    }

    /// <summary>
    /// The slots each module had when a hosted service registered them by hand, plus the one that only its configuration declared.
    /// Existing bindings point at these names.
    /// </summary>
    [Theory]
    [InlineData("Sample.HelloWorld", "Db=System.Data.IDbConnection")]
    [InlineData("Sample.FileImport", "")]
    [InlineData("Sample.ApiPolling", "DirectoryApi=Sample.ApiPolling.Contracts.ISampleDirectoryApiClient")]
    [InlineData("Unisa.CampusNexus.PaymentPlans", "CnsApi=Apperture.Connectors.CampusNexus.ICampusNexusApiClient;Sftp=Apperture.Connectors.Sftp.ISftpFileClient;IntegrationDb=System.Data.IDbConnection")]
    [InlineData("Proof.CampusNexus.StudentReview", "CnsApi=Apperture.Connectors.CampusNexus.ICampusNexusApiClient;IntegrationDb=System.Data.IDbConnection")]
    public void Each_shipped_module_keeps_its_slots(string moduleId, string expected)
    {
        var module = ModuleInputStartupTests.ShippedModules().Single(m => m.GetManifest().Id == moduleId);
        var configuration = ((IIntegrationConfigurationContributor)module).GetIntegrationConfiguration();

        var slots = ConnectionRequirementSlotFactory.ToCapabilitySlots(moduleId, configuration.Connections);

        slots.Should().OnlyContain(s => s.ModuleId == moduleId);
        string.Join(";", slots.Select(s => $"{s.SlotName}={s.ContractType}")).Should().Be(expected);
    }

    private static IntegrationConfiguration Sound(string moduleId = "Test.One") => IntegrationConfiguration.Empty
        .WithSettings<FolderSettings>()
        .WithConnections<TwoConnections>()
        .ForProcedure($"{moduleId}.procedures.run", needs => needs.Setting<FolderSettings>(s => s.Folder).Connection<TwoConnections>(c => c.Database));

    private static IntegrationConfiguration Faulty(string fault)
    {
        const string Run = "Test.One.procedures.run";
        var empty = IntegrationConfiguration.Empty;
        return fault switch
        {
            "settings-twice" => empty.WithSettings<FolderSettings>().WithSettings<FolderSettings>(),
            "connections-twice" => empty.WithConnections<TwoConnections>().WithConnections<TwoConnections>(),
            "duplicate-setting" => empty.WithSettings<DuplicateSettings>(),
            "secret-default" => empty.WithSettings<SecretDefault>(),
            "platform-supplied" => empty.WithSettings<PlatformSuppliedSetting>(),
            "private-connection" => empty.WithConnections<PrivateConnection>(),
            "bad-connection-name" => empty.WithConnections<BadConnectionName>(),
            "duplicate-connection" => empty.WithConnections<DuplicateConnection>(),
            "not-a-client" => empty.WithConnections<NotAClient>(),
            "blank-procedure" => empty.ForProcedure(" ", _ => { }),
            "procedure-twice" => empty.ForProcedure(Run, _ => { }).ForProcedure(Run, _ => { }),
            "unknown-setting" => empty.ForProcedure(Run, needs => needs.Setting<FolderSettings>(s => s.Folder)),
            "unknown-connection" => empty.ForProcedure(Run, needs => needs.Connection<TwoConnections>(c => c.Database)),
            "not-a-property" => empty.WithSettings<FolderSettings>().ForProcedure(Run, needs => needs.Setting<FolderSettings>(s => s.Folder.Length)),
            "unknown-procedure" => empty.ForProcedure("Test.One.procedures.other", _ => { }),
            _ => throw new ArgumentOutOfRangeException(nameof(fault), fault, null),
        };
    }

    private sealed class RowsFromElsewhere
    {
        public IReadOnlyList<FaultyLine>? Lines { get; init; }
    }

    private sealed class FolderSettings
    {
        [Input(Name = "test.folder")]
        public string Folder { get; init; } = "";

        [Input(Name = "test.password")]
        public SecretInput? Password { get; init; }
    }

    private sealed class TwoConnections
    {
        [Connection(Name = "Db", Label = "Database", Help = "Where rows go.", Kind = ConnectionCapabilityKinds.RelationalDb, Verification = ConnectionVerificationExpectation.Advisory)]
        public required IDbConnection Database { get; init; }

        public IDisposable? Archive { get; init; }
    }

    private sealed class DuplicateSettings
    {
        [Input(Name = "same")]
        public string? One { get; init; }

        [Input(Name = "same")]
        public string? Two { get; init; }
    }

    private sealed class SecretDefault
    {
        public SecretInput Token { get; init; } = new(_ => ValueTask.FromResult("built in"));
    }

    private sealed class PlatformSuppliedSetting
    {
        [Input(PlatformSupplied = true)]
        public string? RunKey { get; init; }
    }

    private sealed class PrivateConnection
    {
        [Connection]
        internal IDbConnection? Hidden { get; init; }
    }

    private sealed class BadConnectionName
    {
        [Connection(Name = "my db")]
        public IDbConnection? Db { get; init; }
    }

    private sealed class DuplicateConnection
    {
        public IDbConnection? Db { get; init; }

        [Connection(Name = "db")]
        public IDbConnection? Other { get; init; }
    }

    private sealed class NotAClient
    {
        public string? Text { get; init; }
    }

    private sealed class ConfiguredModule(string id, IntegrationConfiguration configuration) : ModuleBase, IIntegrationConfigurationContributor
    {
        public override ModuleManifest GetManifest() => new(id, id, "1.0.0", "Test module")
        {
            Procedures = [new ModuleProcedureDeclaration($"{id}.procedures.run", "Run", null, null, ProcedureLaunchKind.Workflow, $"{id}.Flow", null)],
        };

        public override async IAsyncEnumerable<WorkflowDefinition> GetDefinitionsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            yield break;
        }

        public IntegrationConfiguration GetIntegrationConfiguration() => configuration;
    }
}
