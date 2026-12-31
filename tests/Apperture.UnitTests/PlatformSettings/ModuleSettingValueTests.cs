using System.Text.Json;
using Apperture.ControlPlane.Security;
using Apperture.Core.Application.Execution;
using Apperture.Core.Application.Integration;
using Apperture.Core.Application.PlatformSettings;
using Apperture.Core.Application.Services;
using Apperture.Core.Domain.Integration;
using Apperture.Core.Security.Secrets.Abstractions;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.RuntimePlane.Engine.Integration;
using Apperture.Shared.Kernel;
using Apperture.Shared.Kernel.Inputs;
using Apperture.UnitTests.Audit;
using FluentAssertions;
using Moq;
using Xunit;
using DomainIntegration = Apperture.Core.Domain.Integration.Integration;

namespace Apperture.UnitTests.PlatformSettings;

/// <summary>A module's setting on its whole way: typed by an operator, checked, saved and read by a step.</summary>
public sealed class ModuleSettingValueTests
{
    private const string IntegrationA = "int-a";
    private const string ModuleA = "Test.A";
    private const string ModuleB = "Test.B";

    public enum Level { Low, High }

    private sealed class EveryType
    {
        [Input(Name = "a.text")] public string? Text { get; init; }

        [Input(Name = "a.longText", LongText = true)] public string? LongText { get; init; }

        [Input(Name = "a.whole")] [InputRange(Min = "1", Max = "100")] public int Whole { get; init; } = 5;

        [Input(Name = "a.big")] public long? Big { get; init; }

        [Input(Name = "a.exact")] public decimal? Exact { get; init; }

        [Input(Name = "a.flag")] public bool Flag { get; init; }

        [Input(Name = "a.date")] public DateOnly? Date { get; init; }

        [Input(Name = "a.time")] public TimeOnly? Time { get; init; }

        [Input(Name = "a.moment")] public DateTimeOffset? Moment { get; init; }

        [Input(Name = "a.duration")] public TimeSpan? Duration { get; init; }

        [Input(Name = "a.level")] public Level? Level { get; init; }

        [Input(Name = "a.address")] public Uri? Address { get; init; }

        [Input(Name = "a.zone")] public TimeZoneInfo? Zone { get; init; }
    }

    private sealed class Other
    {
        [Input(Name = "b.note")] public string? Note { get; init; }
    }

    private sealed class Required
    {
        [Input(Name = "a.folder")] public string Folder { get; init; } = "";
    }

    [Fact]
    public async Task Every_type_reaches_the_step_with_the_value_that_was_typed()
    {
        var typed = new Dictionary<string, (string Text, Func<EveryType, object?> Read, object Expected)>
        {
            ["a.text"] = ("North 5", s => s.Text, "North 5"),
            ["a.longText"] = ("one\ntwo", s => s.LongText, "one\ntwo"),
            ["a.whole"] = ("42", s => s.Whole, 42),
            ["a.big"] = ("9007199254740993", s => s.Big, 9007199254740993L),
            ["a.exact"] = ("0.1000", s => s.Exact, 0.1000m),
            ["a.flag"] = ("true", s => s.Flag, true),
            ["a.date"] = ("2026-01-31", s => s.Date, new DateOnly(2026, 1, 31)),
            ["a.time"] = ("14:30:05", s => s.Time, new TimeOnly(14, 30, 5)),
            ["a.moment"] = ("2026-01-31T14:30:00+02:00", s => s.Moment, new DateTimeOffset(2026, 1, 31, 14, 30, 0, TimeSpan.FromHours(2))),
            ["a.duration"] = ("2.01:30:00", s => s.Duration, new TimeSpan(2, 1, 30, 0)),
            ["a.level"] = ("high", s => s.Level, Level.High),
            ["a.address"] = ("https://example.test/api?x=1", s => s.Address, new Uri("https://example.test/api?x=1")),
            ["a.zone"] = ("Europe/London", s => s.Zone, TimeZoneInfo.FindSystemTimeZoneById("Europe/London")),
        };
        var rig = new Rig();
        typed.Keys.Should().BeEquivalentTo(rig.Declared.Settings.Fields.Select(f => f.Name), "every type must be covered");

        foreach (var (key, value) in typed)
            (await rig.SetAsync(key, value.Text)).Source.Should().Be(PlatformSettingValueSource.Database);

        var read = await rig.Steps.ReadAsync<EveryType>();
        foreach (var (key, value) in typed)
            value.Read(read).Should().Be(value.Expected, key);
        read.Moment!.Value.Offset.Should().Be(TimeSpan.FromHours(2), "the offset is part of the value");

        // What the page shows can be saved again without changing the value.
        foreach (var row in await rig.Service.ListAsync(IntegrationA))
            await rig.SetAsync(row.Key, PlatformSettingsValueCodec.ToDisplayString(row.CurrentValue), row.RowVersionBase64 ?? "AQ==");
        (await rig.Steps.ReadAsync<EveryType>()).Should().BeEquivalentTo(read);
    }

    private sealed class SeveralValues
    {
        [Input(Name = "a.names")] public IReadOnlyList<string>? Names { get; init; }

        [Input(Name = "a.levels")] public Level[]? Levels { get; init; }

        [Input(Name = "a.contacts")] public IReadOnlyList<System.Net.Mail.MailAddress>? Contacts { get; init; }

        [Input(Name = "a.lines")] [InputItems(2)] public IReadOnlyList<SettingLine>? Lines { get; init; }
    }

    private sealed class SettingLine
    {
        public required string Account { get; init; }

        [InputMoney("USD")] public decimal? Limit { get; init; }
    }

    /// <summary>The page sends a list as text that holds JSON. It is saved as JSON, so that nothing reads it as one text.</summary>
    [Fact]
    public async Task A_setting_with_several_values_is_saved_as_a_list_and_reaches_the_step()
    {
        var rig = new Rig(IntegrationConfiguration.Empty.WithSettings<SeveralValues>());

        await rig.SetAsync("a.names", """["North", "", "South"]""");
        await rig.SetAsync("a.levels", """["high"]""");
        await rig.SetAsync("a.contacts", """["ada@example.com"]""");
        await rig.SetAsync("a.lines", """[{"account":"A-1","limit":"10.50"},{}]""");

        var read = await rig.Steps.ReadAsync<SeveralValues>();
        read.Names.Should().Equal("North", "South");
        read.Levels.Should().Equal(Level.High);
        read.Contacts!.Single().Address.Should().Be("ada@example.com");
        read.Lines.Should().ContainSingle().Which.Should().Match<SettingLine>(l => l.Account == "A-1" && l.Limit == 10.50m);
        (await rig.Repository.GetScopedAsync("a.lines", PlatformSettingScopeConstants.IntegrationKind, IntegrationA))!.ValueJson
            .Should().Be("""[{"account":"A-1","limit":10.50}]""");

        foreach (var (key, value, reason) in new[] { ("a.lines", """[{"limit":1}]""", "Row 1: account is required"), ("a.names", """["", null]""", "Value is required"), ("a.names", "North", "must be a list of values") })
            (await new Rig(IntegrationConfiguration.Empty.WithSettings<SeveralValues>()).Invoking(r => r.SetAsync(key, value)).Should().ThrowAsync<ArgumentException>()).Which.Message.Should().Contain(reason);
    }

    [Fact]
    public void The_groups_of_an_input_file_say_where_each_setting_stands_on_the_page()
    {
        var spec = InputSpecification.For<SeveralValues>();
        InputSpecification Grouped() => new(spec.Id, 1, spec.Fields, [new InputGroup("People", ["a.contacts", "a.names"], "Who is told.")]);

        ModuleSettingDefinitions.For(ModuleA, Grouped()).Select(d => (d.Key, d.Placement)).Should().Equal(
            ("a.contacts", new InputPlacement("People", "Who is told.", 0)), ("a.names", new InputPlacement("People", "Who is told.", 1)),
            ("a.levels", new InputPlacement("Other", null, 2)), ("a.lines", new InputPlacement("Other", null, 3)));
        ModuleSettingDefinitions.For(ModuleA, spec).Should().OnlyContain(d => d.Placement == null);
    }

    [Theory]
    [InlineData("a.whole", "0", "must be 1 or more")]
    [InlineData("a.whole", "101", "must be 100 or less")]
    [InlineData("a.whole", "ten", "must be a whole number")]
    [InlineData("a.flag", "yes", "must be true or false")]
    [InlineData("a.level", "medium", "must be one of: Low, High")]
    [InlineData("a.duration", "soon", "must be written as")]
    [InlineData("a.address", "example.test/api", "must be")]
    [InlineData("a.address", "ftp://example.test", "must be")]
    [InlineData("a.address", "https://user:pw@example.test", "must")]
    [InlineData("a.zone", "Mars/Olympus", "must be")]
    public async Task A_value_that_breaks_a_rule_is_refused_and_nothing_is_saved_or_audited(string key, string value, string reason)
    {
        var rig = new Rig();

        var set = () => rig.SetAsync(key, value);

        (await set.Should().ThrowAsync<ArgumentException>()).Which.Message.Should().Contain(reason).And.Contain(key);
        (await rig.Repository.GetScopedAsync(key, PlatformSettingScopeConstants.IntegrationKind, IntegrationA)).Should().BeNull();
        rig.Audit.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Another_modules_setting_is_neither_listed_nor_read_nor_changed()
    {
        var rig = new Rig();

        (await rig.Service.ListAsync(IntegrationA)).Should().OnlyContain(r => r.Key.StartsWith("a."));
        (await rig.Service.GetAsync(IntegrationA, "b.note")).Should().BeNull();
        (await rig.Service.ResetAsync(IntegrationA, "b.note")).Should().BeNull();
        var set = () => rig.SetAsync("b.note", "hello");
        (await set.Should().ThrowAsync<ArgumentException>()).Which.Message.Should().Contain("Unknown integration setting key 'b.note'");
        rig.Audit.Events.Should().BeEmpty();
    }

    /// <summary>Rows written before modules described settings as classes: the form that the general codec writes.</summary>
    [Theory]
    [InlineData("a.text", "North", "\"North\"")]
    [InlineData("a.whole", 42, "42")]
    [InlineData("a.flag", true, "true")]
    [InlineData("a.duration", "00:05:00", "\"00:05:00\"")]
    [InlineData("a.exact", "0.10", "\"0.10\"")]
    [InlineData("a.address", "https://example.test/", "\"https://example.test/\"")]
    [InlineData("a.zone", "Europe/London", "\"Europe/London\"")]
    public void A_row_saved_before_the_change_is_still_read(string key, object value, string json)
    {
        var definition = new Rig().Registry.TryGet(key)!;
        var old = definition with { Input = null };
        object oldValue = definition.ValueType == PlatformSettingValueType.Duration ? TimeSpan.Parse((string)value) : value;
        PlatformSettingsValueCodec.ToStoredJson(old, oldValue).Should().Be(json, "this is what the previous release wrote");

        var (read, problem) = PlatformSettingsValueCodec.ReadStored(definition, json);

        problem.Should().BeNull();
        PlatformSettingsValueCodec.ToDisplayString(read).Should().Be(value is bool ? "true" : value.ToString());
    }

    [Theory]
    [InlineData("a.whole", "0", "0")]
    [InlineData("a.whole", "\"many\"", "many")]
    [InlineData("a.level", "\"Medium\"", "Medium")]
    [InlineData("a.text", "null", "null")]
    [InlineData("a.whole", "{broken", "{broken")]
    public async Task A_saved_value_that_is_no_longer_allowed_is_shown_with_its_reason_and_fails_the_step_by_name(string key, string json, string shown)
    {
        var rig = new Rig(new PlatformSettingValue
        {
            Key = key, ScopeKind = PlatformSettingScopeConstants.IntegrationKind, ScopeId = IntegrationA, ValueJson = json, RowVersion = [1],
        });

        var row = (await rig.Service.GetAsync(IntegrationA, key))!;
        var read = () => rig.Steps.ReadAsync<EveryType>().AsTask();

        PlatformSettingsValueCodec.ToDisplayString(row.CurrentValue).Should().Be(shown);
        row.Problem.Should().Contain(key);
        var thrown = (await read.Should().ThrowAsync<IntegrationConfigurationException>("the default must never stand in for it")).Which;
        thrown.SettingKey.Should().Be(key);
        thrown.Message.Should().Contain(row.Problem);
    }

    [Fact]
    public async Task A_run_without_an_integration_gets_defaults_and_a_missing_required_setting_is_named()
    {
        (await new Rig(scopeIntegration: null).Steps.ReadAsync<EveryType>()).Whole.Should().Be(5);

        var rig = new Rig(IntegrationConfiguration.Empty.WithSettings<Required>());
        var read = () => rig.Steps.ReadAsync<Required>().AsTask();

        var thrown = (await read.Should().ThrowAsync<IntegrationConfigurationException>()).Which;
        thrown.Code.Should().Be("missing_setting");
        thrown.SettingKey.Should().Be("a.folder");
    }

    [Fact]
    public async Task A_class_that_names_a_setting_the_module_does_not_declare_is_an_error_of_the_module()
    {
        var read = () => new Rig().Steps.ReadAsync<Other>().AsTask();

        (await read.Should().ThrowAsync<InvalidOperationException>()).Which.Message.Should().Contain("'b.note', which the module does not declare");
    }

    private sealed class OptionalNumber
    {
        [Input(Name = "a.rows")] public int? Rows { get; init; }

        [Input(Name = "a.on")] public bool? On { get; init; }

        [Input(Name = "a.token")] public SecretInput? Token { get; init; }
    }

    private sealed class ZeroRows
    {
        [Input(Name = "a.rows")] public int Rows { get; init; }
    }

    private sealed class OwnDefaultRows
    {
        [Input(Name = "a.rows")] public int Rows { get; init; } = 500;
    }

    private sealed class PlainOn
    {
        [Input(Name = "a.on")] public bool On { get; init; }
    }

    private sealed class CertainToken
    {
        [Input(Name = "a.token")] public SecretInput Token { get; init; } = null!;
    }

    private sealed class OnlyOn
    {
        [Input(Name = "a.on")] public bool? On { get; init; }
    }

    [Fact]
    public async Task A_smaller_class_of_a_step_cannot_make_up_a_value_for_a_setting_that_is_not_set()
    {
        var steps = new Rig(IntegrationConfiguration.Empty.WithSettings<OptionalNumber>()).Steps;

        async Task Refused<T>(string key) where T : class =>
            (await steps.Invoking(s => s.ReadAsync<T>().AsTask()).Should().ThrowAsync<InvalidOperationException>())
                .Which.Message.Should().Contain($"cannot tell when the setting '{key}' is not set");

        await Refused<ZeroRows>("a.rows");
        await Refused<OwnDefaultRows>("a.rows");
        await Refused<PlainOn>("a.on");
        await Refused<CertainToken>("a.token");
        (await steps.ReadAsync<OnlyOn>()).On.Should().BeNull();
    }

    [Fact]
    public async Task A_row_that_was_never_a_secret_spoils_only_its_own_setting()
    {
        var rig = new Rig(IntegrationConfiguration.Empty.WithSettings<OptionalNumber>(), new PlatformSettingValue
        {
            Key = "a.token", ScopeKind = PlatformSettingScopeConstants.IntegrationKind, ScopeId = IntegrationA, ValueJson = "51423", RowVersion = [1],
        });

        var rows = await rig.Service.ListAsync(IntegrationA);

        var token = rows.Single(r => r.Key == "a.token");
        token.Problem.Should().Contain("a.token").And.Contain("Enter it again").And.NotContain("51423");
        token.IsSecretConfigured.Should().BeFalse();
        token.CurrentValue.ToString().Should().NotContain("51423");
        (await rig.Steps.ReadAsync<OnlyOn>()).On.Should().BeNull();
        var read = () => rig.Steps.ReadAsync<OptionalNumber>().AsTask();
        (await read.Should().ThrowAsync<IntegrationConfigurationException>()).Which.SettingKey.Should().Be("a.token");
    }

    [Fact]
    public void A_secret_never_shows_its_value()
    {
        const string marker = "marker-1f0c";
        var secret = new SecretInput(_ => ValueTask.FromResult(marker));
        var launch = new InputSpecification("test", 1, [new InputField { Name = "token", Type = InputType.Secret }])
            .Check(new Dictionary<string, object?> { ["token"] = marker }, InputCheckOptions.Launch);

        $"{secret}".Should().Be("(secret)");
        JsonSerializer.Serialize(new { secret }).Should().NotContain(marker);
        launch.IsValid.Should().BeFalse();
        launch.Message.Should().NotContain(marker);
    }

    private sealed class Rig
    {
        public Rig(params PlatformSettingValue[] saved) : this(null, IntegrationA, saved)
        {
        }

        public Rig(string? scopeIntegration) : this(null, scopeIntegration, [])
        {
        }

        public Rig(IntegrationConfiguration declared, params PlatformSettingValue[] saved) : this(declared, IntegrationA, saved)
        {
        }

        private Rig(IntegrationConfiguration? declared, string? scopeIntegration, PlatformSettingValue[] saved)
        {
            Declared = declared ?? IntegrationConfiguration.Empty.WithSettings<EveryType>();
            Repository = new PlatformSettingRepositoryFake(saved);
            var configurations = new IntegrationConfigurationRegistry(
            [
                new ModuleIntegrationConfigurationBinding(ModuleA, Declared),
                new ModuleIntegrationConfigurationBinding(ModuleB, IntegrationConfiguration.Empty.WithSettings<Other>()),
            ]);
            Registry = new CompositeIntegrationSettingDefinitionRegistry(new IntegrationSettingDefinitionRegistry(), configurations, []);
            var resolver = new IntegrationSettingsResolver(Registry, Repository);

            var integrations = new Mock<IIntegrationRepository>();
            ValueTask<DomainIntegration?> Find(IntegrationId id) => ValueTask.FromResult<DomainIntegration?>(
                new DomainIntegration(id, "Test", ModuleA, null, IntegrationState.Active, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow));
            integrations.Setup(x => x.GetByIdAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>())).Returns((IntegrationId id, CancellationToken _) => Find(id));
            integrations.Setup(x => x.GetByIdForUpdateAsync(It.IsAny<IntegrationId>(), It.IsAny<CancellationToken>())).Returns((IntegrationId id, CancellationToken _) => Find(id));
            Service = new IntegrationSettingsService(
                Registry,
                Repository,
                resolver,
                PlatformSettingOptionProviderTestHarness.CreateCoordinator(Mock.Of<IPlatformSettingOptionProvider>(), integrations: integrations),
                new PlatformSettingSecretMaterialProvisioner(Mock.Of<ISecretStore>()),
                integrations.Object,
                Audit);

            var scope = new Mock<IIntegrationExecutionScopeAccessor>();
            scope.SetupGet(s => s.ModuleId).Returns(ModuleA);
            scope.SetupGet(s => s.IntegrationId).Returns(scopeIntegration);
            Steps = new IntegrationSettingsAccessor(scope.Object, configurations, resolver, Mock.Of<ISettingSecretResolver>());
        }

        public IntegrationConfiguration Declared { get; }
        public PlatformSettingRepositoryFake Repository { get; }
        public IIntegrationSettingDefinitionRegistry Registry { get; }
        public AuditRecording Audit { get; } = new();
        public IntegrationSettingsService Service { get; }
        public IntegrationSettingsAccessor Steps { get; }

        public Task<PlatformSettingResolvedValue> SetAsync(string key, string value, string? rowVersion = null) =>
            Service.SetAsync(IntegrationA, key, new PlatformSettingUpdatePayload { ScalarValue = value }, rowVersion);
    }
}
