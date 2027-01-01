using System.Text.Json;
using System.Text.Json.Nodes;
using Apperture.ConnectorResolution;
using Apperture.Connectors.CampusNexus;
using Apperture.Core.Domain.Connector;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>A description can be saved and read back unchanged, and nothing in a saved one is silently ignored.</summary>
public sealed class InputSpecificationJsonTests
{
    [Fact]
    public void Every_property_of_every_type_survives_the_round_trip()
    {
        var spec = new InputSpecification("test.all", 4,
        [
            new InputField { Name = "text", Type = InputType.Text, Label = "Text", Help = "Say \"hello\".", Required = true, MinLength = 1, MaxLength = 9 },
            new InputField { Name = "long", Type = InputType.LongText, Default = "a\nb" },
            new InputField { Name = "whole", Type = InputType.WholeNumber, Default = 9007199254740993L, Min = long.MinValue, Max = long.MaxValue },
            new InputField { Name = "exact", Type = InputType.Decimal, Default = 0.10m, Min = 0.01m, Max = 12345678901234567890.123456789m },
            new InputField { Name = "flag", Type = InputType.YesNo, Default = true },
            new InputField { Name = "day", Type = InputType.Date, Default = new DateOnly(2026, 1, 31), Min = new DateOnly(2026, 1, 1) },
            new InputField { Name = "start", Type = InputType.Time, Default = new TimeOnly(14, 30, 5, 250) },
            new InputField { Name = "moment", Type = InputType.DateTime, Default = new DateTimeOffset(2026, 1, 31, 14, 30, 0, TimeSpan.FromHours(-5)) },
            new InputField { Name = "wait", Type = InputType.Duration, Default = TimeSpan.FromMinutes(90), Max = TimeSpan.FromDays(2) },
            new InputField { Name = "region", Type = InputType.Choice, Default = "n", Choices = [new InputChoice("n", "North"), new InputChoice("s")] },
            new InputField { Name = "contact", Type = InputType.EmailAddress, Default = "ada@example.com" },
            new InputField { Name = "budget", Type = InputType.Money, Currency = "USD", Decimals = 3, Default = 1.250m, Max = 9m },
            new InputField { Name = "regions", Type = InputType.SeveralChoices, MinItems = 1, Default = new InputList(["n"]), Choices = [new InputChoice("n", "North"), new InputChoice("s")] },
            new InputField { Name = "days", Type = InputType.List, ItemType = InputType.Date, MaxItems = 5, Min = new DateOnly(2026, 1, 1), Default = new InputList([new DateOnly(2026, 1, 31)]) },
            new InputField { Name = "amounts", Type = InputType.List, ItemType = InputType.Money, Currency = "EUR", Decimals = 2 },
            new InputField
            {
                Name = "lines", Type = InputType.Rows, MinItems = 1, MaxItems = 9,
                Columns = [new InputField { Name = "account", Type = InputType.Text, Required = true, MaxLength = 5 }, new InputField { Name = "copies", Type = InputType.WholeNumber, Default = 1L }],
                Default = new InputList([new InputRow(new Dictionary<string, object?> { ["account"] = "A-1", ["copies"] = 2L })]),
            },
            new InputField { Name = "retryOf", Type = InputType.Text, PlatformSupplied = true },
        ],
        [new InputGroup("Lists", ["regions", "days"], "Several of each."), new InputGroup("Rest", ["text"])]);
        spec.Fields.Select(f => f.Type).Should().Contain(Enum.GetValues<InputType>().Except([InputType.WebAddress, InputType.TimeZone, InputType.Secret]), "every type with a form of its own in JSON is covered");
        spec.Faults.Should().BeEmpty();

        var read = InputSpecification.FromJson(spec.ToJson());

        read.ToJson().Should().Be(spec.ToJson());
        read.Should().Be(spec);
        read.Fields.Should().BeEquivalentTo(spec.Fields, o => o.WithStrictOrdering());
        read.Find("whole")!.Default.Should().Be(9007199254740993L);
        read.Find("lines")!.Default.Should().Be(spec.Find("lines")!.Default);
        read.Groups.Should().BeEquivalentTo(spec.Groups, o => o.WithStrictOrdering());
    }

    /// <summary>The way a form receives them: inside the answer of the Management API, written and read with the web defaults.</summary>
    [Fact]
    public void A_description_inside_a_larger_document_arrives_unchanged()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var sent = new Envelope(InputSpecification.For<Small>(), new InputField { Name = "modules.test.apiKey", Type = InputType.Secret, Label = "Key", Required = true });

        var read = JsonSerializer.Deserialize<Envelope>(JsonSerializer.Serialize(sent, web), web)!;

        read.Inputs.Should().Be(sent.Inputs);
        read.Field.Should().BeEquivalentTo(sent.Field);
        JsonSerializer.Deserialize<Envelope>("{\"inputs\":null,\"field\":null}", web).Should().Be(new Envelope(null, null));
        FluentActions.Invoking(() => JsonSerializer.Deserialize<Envelope>("{\"field\":{\"name\":\"a\",\"type\":\"hologram\"}}", web)).Should().Throw<InputSpecificationException>().Which.Problems.Should().ContainSingle("only the type is wrong");
        FluentActions.Invoking(() => JsonSerializer.Deserialize<Envelope>("{\"field\":{\"name\":\"a\",\"type\":\"choice\"}}", web)).Should().Throw<InputSpecificationException>("its rules are checked as well");
        FluentActions.Invoking(() => JsonSerializer.Deserialize<Envelope>("{\"field\":{\"type\":\"text\"}}", web)).Should().Throw<InputSpecificationException>().WithMessage("*no name*");
    }

    [Fact]
    public void Every_field_of_every_built_in_connector_can_be_sent_to_the_form()
    {
        var registry = new InMemoryConnectorDefinitionRegistry();
        new CampusNexusConnectorDefinitionContributor().Contribute(registry);
        foreach (var connector in registry.GetAll().Append(WellKnownConnectorDefinitions.CreatePlatformSql()).Append(WellKnownConnectorDefinitions.CreatePlatformSftp()))
        {
            foreach (var field in connector.ConnectionFields.Select(f => f.ToInput(required: false)))
                JsonSerializer.Deserialize<InputField>(JsonSerializer.Serialize(field)).Should().BeEquivalentTo(field);
        }
    }

    /// <summary>One faulty connector would otherwise make the whole list unreadable for operators.</summary>
    [Fact]
    public void A_connector_with_a_field_that_no_form_can_show_is_refused_when_it_is_registered()
    {
        ConnectorDefinition With(ConnectionFieldDescriptor field) =>
            new(new ConnectorDefinitionId("Test.One"), "One", null, new Dictionary<string, string>()) { ConnectionFields = [field] };
        var registry = new InMemoryConnectorDefinitionRegistry();

        foreach (var faulty in new[]
        {
            new ConnectionFieldDescriptor("Client ID", "Client", false),
            new ConnectionFieldDescriptor("Mode", "Mode", false) { Type = InputType.Choice },
            new ConnectionFieldDescriptor("Port", "Port", false) { Type = InputType.WholeNumber, Min = 1 },
            new ConnectionFieldDescriptor("Fee", "Fee", false) { Type = InputType.Money },
            new ConnectionFieldDescriptor("Hosts", "Hosts", false) { Type = InputType.SeveralChoices, Choices = [new InputChoice("a")] },
        })
            FluentActions.Invoking(() => registry.Register(With(faulty))).Should().Throw<InputSpecificationException>().WithMessage($"*{faulty.Key}*");

        registry.GetAll().Should().BeEmpty();
        FluentActions.Invoking(() => registry.Register(With(new ConnectionFieldDescriptor("Fee", "Fee", false) { Type = InputType.Money })))
            .Should().Throw<InputSpecificationException>().WithMessage("*'Fee' is an amount of money, which a connection does not support.*");
    }

    private sealed record Envelope(InputSpecification? Inputs, InputField? Field);

    [Fact]
    public void A_description_that_was_read_back_checks_values_like_the_original()
    {
        var read = InputSpecification.FromJson(InputSpecification.For<Small>().ToJson());

        read.Check(new Dictionary<string, object?> { ["count"] = 3 }, InputCheckOptions.Launch).Values["count"].Should().Be(3L);
        read.Check(new Dictionary<string, object?> { ["count"] = 6 }, InputCheckOptions.Launch).Message.Should().Contain("must be 5 or less");
    }

    [Theory]
    [InlineData("surprise", "at the top")]
    [InlineData("fields[0].surprise", "on a field")]
    public void A_property_this_version_does_not_know_is_refused(string where, string because)
    {
        var json = JsonNode.Parse(InputSpecification.For<Small>().ToJson())!;
        (where.StartsWith("fields") ? json["fields"]![0]! : json)["surprise"] = true;

        var read = () => InputSpecification.FromJson(json.ToJsonString());

        read.Should().Throw<InputSpecificationException>(because).WithMessage("*unknown or unreadable property 'surprise'*");
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"colour"}]}""")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"wholeNumber","max":"many"}]}""")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"choice"}]}""")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"list","itemType":"colour"}]}""")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"list","itemType":"wholeNumber","default":["many"]}]}""")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"rows","columns":[{"name":"y","type":"text","surprise":1}]}]}""")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"text"}],"groups":[{"title":"One","fields":["y"]}]}""")]
    [InlineData("""{"id":"a","version":1,"fields":[{"name":"x","type":"text"}],"groups":[{"title":"One","fields":["x"],"surprise":1}]}""")]
    public void Unusable_json_is_refused(string json)
    {
        var read = () => InputSpecification.FromJson(json);

        read.Should().Throw<InputSpecificationException>();
    }

    /// <summary>The default cannot be read by faulty rules, and must not hide what is wrong with them.</summary>
    [Fact]
    public void A_default_of_a_table_with_a_faulty_column_does_not_hide_the_fault()
    {
        var read = () => InputSpecification.FromJson("""{"id":"a","version":1,"fields":[{"name":"x","type":"rows","columns":[{"name":"y","type":"wholeNumber","min":5,"max":4}],"default":[{"y":5}]}]}""");

        read.Should().Throw<InputSpecificationException>().Which.Problems.Should().ContainSingle().Which.Message.Should().Contain("has a faulty column. Input 'y' can never be valid");
    }

    private sealed class Small
    {
        [InputRange(1, 5)]
        public int Count { get; init; }
    }
}
