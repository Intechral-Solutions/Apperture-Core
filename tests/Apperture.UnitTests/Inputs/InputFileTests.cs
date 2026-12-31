using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;
using Apperture.TestFixtures.UnusedInputFile;
using FluentAssertions;
using Json.Schema;
using Sample.ApiPolling;
using Sample.FileImport;
using Xunit;

namespace Apperture.UnitTests.Inputs;

/// <summary>What an input file may add to a class, everything it may not, and that the published schema says the same about its shape.</summary>
public sealed class InputFileTests
{
    private const string FileName = "basis.inputs.json";

    private static readonly Lazy<JsonSchema> Published = new(() =>
        JsonSchema.FromText(File.ReadAllText(Path.Combine(RepositoryRoot.Find(), "schemas", "apperture-input-file.schema.json"))));

    /// <summary>Files that every reader accepts.</summary>
    public static TheoryData<string> Sound() => new()
    {
        """{"id":"test.basis"}""",
        """{"$schema":"https://example.com/schema.json","id":"test.basis","groups":[],"fields":{}}""",
        """{"id":"test.basis","groups":[{"title":"One","help":"Why.","fields":["note","name"]}]}""",
        """{"id":"test.basis","fields":{"maxRows":{"label":"Rows","help":"Each file.","min":10,"max":"400"}}}""",
        """{"id":"test.basis","fields":{"note":{"required":true,"minLength":3,"maxLength":40}}}""",
        """{"id":"test.basis","fields":{"tags":{"minItems":2,"maxItems":5,"maxLength":9}}}""",
        """{"id":"test.basis","fields":{"day":{"min":"2026-02-01"}}}""",
        """{"id":"test.basis","fields":{"onError":{"choices":[{"value":"stop","label":"Stop"},{"value":"skip"}]}}}""",
        """{"id":"test.basis","fields":{"lines":{"columns":{"amount":{"label":"How much","max":50}}}}}""",
        """{"id":"test.basis","fields":{"note":{"maxLength":40.0}}}""",
    };

    /// <summary>One row for each rule. The last column says whether the schema can know it: it has never seen the class.</summary>
    public static TheoryData<string, string, bool> Faulty() => new()
    {
        { "{", "is not valid JSON", true },
        { "[]", "must be a JSON object", true },
        { """{"fields":{}}""", "has no id", true },
        { """{"id":"  "}""", "is for the inputs '  ', not for 'test.basis'", true },
        { """{"id":"test.other"}""", "is for the inputs 'test.other', not for 'test.basis'", false },
        { """{"id":"test.basis","layout":"wide"}""", "unknown or unreadable property 'layout'", true },
        { """{"id":"test.basis","$schema":5}""", "unknown or unreadable property '$schema'", true },
        { """{"id":"test.basis","fields":[]}""", "unknown or unreadable property 'fields'", true },
        { """{"id":"test.basis","groups":{}}""", "has a group that cannot be read", true },
        { """{"id":"test.basis","groups":[{"title":"One"}]}""", "has a group that cannot be read", true },
        { """{"id":"test.basis","groups":[{"title":"One","fields":["name"],"icon":"x"}]}""", "has a group that cannot be read", true },
        { """{"id":"test.basis","groups":[{"title":" ","fields":["name"]}]}""", "A group of inputs has no title", true },
        { """{"id":"test.basis","groups":[{"title":"One","fields":[]}]}""", "The group 'One' has no inputs", true },
        { """{"id":"test.basis","groups":[{"title":"One","fields":["name","name"]}]}""", "is in a group more than once", true },
        { """{"id":"test.basis","groups":[{"title":"One","fields":["name"]},{"title":"Two","fields":["name"]}]}""", "is in a group more than once", false },
        { """{"id":"test.basis","groups":[{"title":"One","fields":["name"]},{"title":"one ","fields":["note"]}]}""", "Two groups have the title 'one '", false },
        { """{"id":"test.basis","groups":[{"title":"other","fields":["name"]}]}""", "A group has the title 'Other'", true },
        { """{"id":"test.basis","groups":[{"title":"One","fields":["nmae"]}]}""", "names the input 'nmae' in a group. Its class has no such input", false },
        { """{"id":"test.basis","groups":[{"title":"One","fields":["name","retry"]}]}""", "puts 'retry' in a group, but Apperture supplies that value", false },
        { """{"id":"test.basis","fields":{"nmae":{}}}""", "describes 'fields.nmae'. Its class has no such input", false },
        { """{"id":"test.basis","fields":{"retry":{}}}""", "describes 'fields.retry', but Apperture supplies that value", false },
        { """{"id":"test.basis","fields":{"name":"Full name"}}""", "must describe 'fields.name' with a JSON object", true },
        { """{"id":"test.basis","fields":{"name":{"colour":"red"}}}""", "unknown or unreadable property 'fields.name.colour'", true },
        { """{"id":"test.basis","fields":{"name":{"label":" "}}}""", "unknown or unreadable property 'fields.name.label'", true },
        { """{"id":"test.basis","fields":{"name":{"help":5}}}""", "unknown or unreadable property 'fields.name.help'", true },
        { """{"id":"test.basis","fields":{"name":{"type":"longText"}}}""", "sets 'fields.name.type', which only the class can", true },
        { """{"id":"test.basis","fields":{"maxRows":{"default":5}}}""", "sets 'fields.maxRows.default', which only the class can", true },
        { """{"id":"test.basis","fields":{"maxRows":{"fromSetting":"x"}}}""", "sets 'fields.maxRows.fromSetting', which only the class can", true },
        { """{"id":"test.basis","fields":{"name":{"required":false}}}""", "makes 'fields.name' optional, which would loosen the rule", true },
        { """{"id":"test.basis","fields":{"note":{"required":false}}}""", "has 'fields.note.required' set to false. Leave it out", true },
        { """{"id":"test.basis","fields":{"maxRows":{"required":true}}}""", "is required and also has a default", false },
        { """{"id":"test.basis","fields":{"maxRows":{"min":0}}}""", "sets 'fields.maxRows.min' to 0, which would loosen the limit 1 of its class", false },
        { """{"id":"test.basis","fields":{"maxRows":{"max":501}}}""", "sets 'fields.maxRows.max' to 501, which would loosen the limit 500 of its class", false },
        { """{"id":"test.basis","fields":{"maxRows":{"min":true}}}""", "unknown or unreadable property 'fields.maxRows.min'", true },
        { """{"id":"test.basis","fields":{"maxRows":{"max":"many"}}}""", "unknown or unreadable property 'fields.maxRows.max'", false },
        { """{"id":"test.basis","fields":{"maxRows":{"max":50}}}""", "has a default that is not allowed: it must be 50 or less", false },
        { """{"id":"test.basis","fields":{"day":{"min":"2026-02-01","max":"2026-01-01"}}}""", "can never be valid", false },
        { """{"id":"test.basis","fields":{"note":{"minLength":1}}}""", "sets 'fields.note.minLength' to 1, which would loosen the limit 2", false },
        { """{"id":"test.basis","fields":{"note":{"maxLength":41}}}""", "sets 'fields.note.maxLength' to 41, which would loosen the limit 40", false },
        { """{"id":"test.basis","fields":{"note":{"maxLength":3000000000}}}""", "unknown or unreadable property 'fields.note.maxLength'", true },
        { """{"id":"test.basis","fields":{"note":{"maxLength":4.5}}}""", "unknown or unreadable property 'fields.note.maxLength'", true },
        { """{"id":"test.basis","fields":{"tags":{"minItems":1}}}""", "sets 'fields.tags.minItems' to 1, which would loosen the limit 2", false },
        { """{"id":"test.basis","fields":{"tags":{"maxItems":11}}}""", "sets 'fields.tags.maxItems' to 11, which would loosen the limit 10", false },
        { """{"id":"test.basis","fields":{"tags":{"maxItems":"3"}}}""", "unknown or unreadable property 'fields.tags.maxItems'", true },
        { """{"id":"test.basis","fields":{"onError":{"choices":[]}}}""", "has a list 'fields.onError.choices' that cannot be read", true },
        { """{"id":"test.basis","fields":{"onError":{"choices":["skip"]}}}""", "has a list 'fields.onError.choices' that cannot be read", true },
        { """{"id":"test.basis","fields":{"onError":{"choices":[{"value":"skip","label":5}]}}}""", "has a list 'fields.onError.choices' that cannot be read", true },
        { """{"id":"test.basis","fields":{"onError":{"choices":[{"value":"wait"}]}}}""", "adds the choice 'wait' to 'fields.onError'", false },
        { """{"id":"test.basis","fields":{"lines":{"columns":{"colour":{}}}}}""", "describes 'fields.lines.columns.colour'. Its class has no such input", false },
        { """{"id":"test.basis","fields":{"lines":{"columns":{"amount":{"max":101}}}}}""", "sets 'fields.lines.columns.amount.max' to 101, which would loosen the limit 100", false },
        { """{"id":"test.basis","fields":{"name":{"columns":{}}}}""", "unknown or unreadable property 'fields.name.columns'", false },
    };

    [Theory]
    [MemberData(nameof(Sound))]
    public void A_sound_file_is_accepted_by_the_loader_and_by_the_schema(string json)
    {
        With(json).Faults.Should().BeEmpty();
        IsAllowedBySchema(json).Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(Faulty))]
    public void Each_fault_is_named_and_the_schema_refuses_what_it_can_know(string json, string expected, bool inSchema)
    {
        var spec = With(json);

        spec.Faults.Should().Contain(f => f.Message.Contains(expected)).And.OnlyContain(f => f.Message.StartsWith($"The input file '{FileName}'"));
        FluentActions.Invoking(spec.ToJson).Should().Throw<InputSpecificationException>("a faulty description cannot be used");
        IsAllowedBySchema(json).Should().Be(!inSchema);
    }

    [Fact]
    public void Groups_order_the_form_and_an_input_nobody_grouped_is_not_lost()
    {
        var spec = With("""{"id":"test.basis","groups":[{"title":"Second things","help":"Why.","fields":["note"]},{"title":"First things","fields":["maxRows","name"]}]}""");

        spec.Sections.Select(s => (s.Title, s.Help)).Should().Equal(("Second things", "Why."), ("First things", null), ("Other", null));
        spec.Sections.SelectMany(s => s.Fields).Should().Equal(spec.Fields, "problems are listed in the order of the form");
        spec.Fields.Select(f => f.Name).Should().Equal("note", "maxRows", "name", "onError", "tags", "day", "lines", "retry");
        InputSpecification.FromJson(spec.ToJson()).Sections.Select(s => s.Title).Should().Equal("Second things", "First things", "Other");
        spec.ForOperator().Sections[^1].Fields.Select(f => f.Name).Should().NotContain("retry");
    }

    [Fact]
    public void Wording_and_stricter_limits_replace_those_of_the_class_and_nothing_else()
    {
        var before = InputSpecification.For<Basis>();

        var spec = With("""
            {"id":"test.basis","fields":{
              "maxRows":{"label":"Rows","help":"Each file.","max":400},
              "onError":{"choices":[{"value":"stop","label":"Stop the import"}]},
              "lines":{"maxItems":4,"columns":{"amount":{"label":"How much","max":50}}}}}
            """);

        spec.Faults.Should().BeEmpty();
        spec.Find("maxRows").Should().BeEquivalentTo(before.Find("maxRows")! with { Label = "Rows", Help = "Each file.", Max = 400L });
        spec.Find("name").Should().BeSameAs(before.Find("name"));
        spec.Find("onError")!.Choices.Should().Equal(new InputChoice("stop", "Stop the import"));
        var check = spec.Check(
            new Dictionary<string, object?> { ["name"] = "Ada", ["maxRows"] = 401, ["onError"] = "skip", ["lines"] = "[{\"account\":\"A\",\"amount\":51}]" }, InputCheckOptions.Launch);
        check.Problems.Select(p => p.Field).Should().Equal("maxRows", "onError", "lines");
        check.Message.Should().Contain("How much (amount) must be 50 or less");
    }

    /// <summary>The setting would then hold values that the input refuses.</summary>
    [Fact]
    public void An_input_made_stricter_than_its_setting_no_longer_fits_it()
    {
        var setting = InputSpecification.For<Basis>().Find("maxRows")!;

        With("""{"id":"test.basis","fields":{"maxRows":{"max":400}}}""").Find("maxRows")!.FindSettingFaults(setting)
            .Should().ContainSingle().Which.Should().Contain("allows values that the input refuses");
    }

    /// <summary>A file limits what can be asked for from now on. What was accepted before it must still run.</summary>
    [Fact]
    public void A_step_still_reads_a_choice_that_its_file_took_away()
    {
        var spec = InputSpecification.For<NarrowedInputs>();
        spec.Find("onFailure")!.Choices.Select(c => c.Value).Should().Equal("Skip");
        spec.Check(new Dictionary<string, object?> { ["onFailure"] = "Stop" }, InputCheckOptions.Launch).IsValid.Should().BeFalse();

        var accepted = new Dictionary<string, object?> { ["onFailure"] = "stop" };

        accepted.ReadInputs<NarrowedInputs>().OnFailure.Should().Be(OnFailure.Stop);
        accepted["onFailure"] = "wait";
        FluentActions.Invoking(() => accepted.ReadInputs<NarrowedInputs>()).Should().Throw<InputReadException>().WithMessage("*must be one of: Skip, Stop.*");
    }

    [Fact]
    public void A_fault_of_the_class_is_not_blamed_on_a_file_that_only_changes_its_wording() =>
        InputSpecification.For<FaultyInputs>().Faults.Should().ContainSingle()
            .Which.Message.Should().StartWith("Input 'lines' has a default that is not allowed").And.Contain("How many");

    [Fact]
    public void The_files_of_the_samples_are_found_beside_their_classes()
    {
        InputSpecification.For<ImportInputs>().Groups.Select(g => g.Title).Should().Equal("What to import", "When a row fails");
        InputSpecification.For<ApiPollingSettings>().Groups.Select(g => g.Title).Should().Equal("What to poll", "When a record fails");
        InputSpecification.For<PollInputs>().Find("pageSize")!.Max.Should().Be(500L);
        InputSpecification.For<PollInputs>().Faults.Should().BeEmpty("its setting has the same limit, in a file of its own");
        InputFiles.FindFaults(typeof(ImportInputs).Assembly).Should().BeEmpty();
        InputFiles.FindFaults(typeof(PollInputs).Assembly).Should().BeEmpty();
    }

    [Fact]
    public void Every_input_file_in_the_repository_fits_the_published_schema()
    {
        var files = Directory.EnumerateFiles(Path.Combine(RepositoryRoot.Find(), "src"), "*.inputs.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();

        files.Should().HaveCountGreaterThanOrEqualTo(3);
        files.Where(f => !IsAllowedBySchema(File.ReadAllText(f))).Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"id":"test.bassi"}""", "is for the inputs 'test.bassi', which no class in Made.Up describes. Check its id.")]
    [InlineData("""{"fields":{}}""", "has no id, so it is not known which inputs it describes.")]
    [InlineData("{", "is not valid JSON.")]
    public void A_file_that_belongs_to_nothing_is_a_fault(string json, string expected) =>
        InputFiles.FindFaults(new MadeUpAssembly(("Made.Up.one.inputs.json", json))).Should().ContainSingle()
            .Which.Should().StartWith("The input file 'Made.Up.one.inputs.json'").And.Contain(expected);

    [Fact]
    public void Two_files_for_one_class_are_a_fault_and_other_resources_are_left_alone()
    {
        const string basis = """{"id":"test.basis"}""";

        InputFiles.FindFaults(new MadeUpAssembly(("a.inputs.json", basis), ("b.inputs.json", basis), ("c.json", "{"))).Should().ContainSingle()
            .Which.Should().Be("The input files 'a.inputs.json' and 'b.inputs.json' have the same id 'test.basis'.");
        InputFiles.FindFaults(new MadeUpAssembly(("a.inputs.json", basis), ("c.json", "{"))).Should().BeEmpty();
    }

    /// <summary>A class for the columns of a table has an id too, but its file is never read.</summary>
    [Fact]
    public void A_file_for_a_class_that_nothing_uses_is_a_fault_once_all_uses_are_known()
    {
        var assembly = new MadeUpAssembly(("a.inputs.json", $$"""{"id":"{{typeof(Line).FullName}}"}"""), ("b.inputs.json", """{"id":"test.basis"}"""));

        InputFiles.FindFaults(assembly).Should().BeEmpty();
        InputFiles.FindFaults(assembly, [InputSpecification.For<Basis>()]).Should().ContainSingle()
            .Which.Should().StartWith("The input file 'a.inputs.json'").And.Contain("which no procedure, operation or settings of the module use");
    }

    [Fact]
    public void A_host_does_not_start_with_a_file_that_belongs_to_nothing()
    {
        var validate = () => IntegrationConfigurationValidator.ThrowIfInvalid([new UnusedInputFileModule()]);

        validate.Should().Throw<InvalidOperationException>().Which.Message.Should()
            .Contain("module 'Test.UnusedInputFile': The input file").And.Contain("misspelt.inputs.json").And.Contain("'Test.UnusedInputFile.imprt'")
            .And.Contain("narrowed.inputs.json", "the only module of the assembly does not use its class");
    }

    private static InputSpecification With(string json) => InputSpecification.For<Basis>().WithFile(json, FileName);

    private static bool IsAllowedBySchema(string json)
    {
        try
        {
            return Published.Value.Evaluate(JsonNode.Parse(json)).IsValid;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>An assembly with these files, whose classes are <see cref="Basis"/> and <see cref="Line"/>.</summary>
    private sealed class MadeUpAssembly(params (string Name, string Json)[] files) : Assembly
    {
        public override string[] GetManifestResourceNames() => files.Select(f => f.Name).ToArray();

        public override Stream? GetManifestResourceStream(string name) => new MemoryStream(Encoding.UTF8.GetBytes(files.Single(f => f.Name == name).Json));

        public override Type[] GetTypes() => [typeof(Basis), typeof(Line)];

        public override AssemblyName GetName() => new("Made.Up");
    }

    [InputSpec("test.basis")]
    private sealed class Basis
    {
        public string Name { get; init; } = "";

        [InputRange(1, 500)]
        public int MaxRows { get; init; } = 100;

        [InputLength(40, Min = 2)]
        public string? Note { get; init; }

        [InputChoices("skip", "stop")]
        public string? OnError { get; init; }

        [InputItems(10, Min = 2)]
        [InputLength(20)]
        public IReadOnlyList<string>? Tags { get; init; }

        public DateOnly? Day { get; init; }

        public IReadOnlyList<Line>? Lines { get; init; }

        [Input(PlatformSupplied = true)]
        public int? Retry { get; init; }
    }

    private sealed class Line
    {
        public string Account { get; init; } = "";

        [InputRange("0", "100")]
        public decimal? Amount { get; init; }
    }
}
