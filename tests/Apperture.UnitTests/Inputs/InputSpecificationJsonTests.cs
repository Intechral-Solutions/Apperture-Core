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
            new InputField { Name = "retryOf", Type = InputType.Text, PlatformSupplied = true },
        ]);
        spec.Faults.Should().BeEmpty();

        var read = InputSpecification.FromJson(spec.ToJson());

        read.ToJson().Should().Be(spec.ToJson());
        read.Should().Be(spec);
        read.Fields.Should().BeEquivalentTo(spec.Fields, o => o.WithStrictOrdering());
        read.Fields[2].Default.Should().Be(9007199254740993L);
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
        FluentActions.Invoking(() => JsonSerializer.Deserialize<Envelope>("{\"field\":{\"name\":\"a\",\"type\":\"hologram\"}}", web)).Should().Throw<InputSpecificationException>();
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
        })
            FluentActions.Invoking(() => registry.Register(With(faulty))).Should().Throw<InputSpecificationException>().WithMessage($"*{faulty.Key}*");

        registry.GetAll().Should().BeEmpty();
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
    public void Unusable_json_is_refused(string json)
    {
        var read = () => InputSpecification.FromJson(json);

        read.Should().Throw<InputSpecificationException>();
    }

    private sealed class Small
    {
        [InputRange(1, 5)]
        public int Count { get; init; }
    }
}
