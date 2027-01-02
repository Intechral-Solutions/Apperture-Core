using Apperture.Management.Client;
using Apperture.Management.Ui.Client.Pages.Execution;
using Apperture.Shared.Kernel.Inputs;
using Bunit;
using FluentAssertions;
using Moq;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>The launch page: what it sends, and that a form that was exchanged for another stops nothing.</summary>
public sealed class ExecutionStartFormTests : GovernancePageTestBase
{
    private readonly List<IReadOnlyDictionary<string, object?>?> _sent = [];

    public ExecutionStartFormTests()
    {
        Client.Setup(c => c.GetIntegrationsAsync(It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new IntegrationDto("int-1", "Import", "Test.One", null, "Active", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)]);
        Client.Setup(c => c.GetOperationsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        Client.Setup(c => c.GetIntegrationOperatorDetailAsync("int-1", It.IsAny<CancellationToken>())).ReturnsAsync(ItemRead.Missing<IntegrationOperatorDetailDto>());
        Client.Setup(c => c.GetIntegrationProceduresAsync("int-1", It.IsAny<CancellationToken>())).ReturnsAsync(new IntegrationProcedureListDto(true,
            [new("asks", "Asks", null, null, "workflow", "a", true, []), new("silent", "Silent", null, null, "workflow", "b", true, [])]));
        var inputs = new InputSpecification("test", 1,
        [
            new InputField { Name = "name", Type = InputType.Text, Label = "Name", Required = true },
            new InputField { Name = "strict", Type = InputType.YesNo, Label = "Strict" },
        ]);
        Detail("asks", inputs, new() { ["strict"] = new(System.Text.Json.JsonSerializer.SerializeToElement(true), "setting") });
        Detail("silent", null, []);
        Client.Setup(c => c.LaunchIntegrationProcedureAsync("int-1", It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, object?>?>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .Callback((string _, string _, IReadOnlyDictionary<string, object?>? values, string? _, string? _, CancellationToken _) => _sent.Add(values))
            .ReturnsAsync(new IntegrationProcedureLaunchClientResult(true, new("run-1", null, null, "a", "Pending", "workflow"), 202, null, null));
    }

    [Fact]
    public void Only_what_was_typed_is_sent()
    {
        var page = Open();
        Choose(page, "asks");
        page.WaitForElement("#run-input-name").Input("Ada");

        Launch(page);

        page.WaitForAssertion(() => _sent.Should().ContainSingle());
        _sent[0].Should().BeEquivalentTo(new Dictionary<string, object?> { ["name"] = "Ada" }, "the setting was left alone");
    }

    [Fact]
    public void A_procedure_that_asks_for_nothing_starts_after_another_form_was_left_empty()
    {
        var page = Open();
        Choose(page, "asks");
        page.WaitForElement("#run-input-name");
        Choose(page, "silent");
        page.WaitForAssertion(() => page.Markup.Should().Contain("This asks for nothing."));

        Launch(page);

        page.WaitForAssertion(() => _sent.Should().ContainSingle());
    }

    private void Detail(string id, InputSpecification? inputs, Dictionary<string, InputStartingValueDto> starting) =>
        Client.Setup(c => c.GetIntegrationProcedureAsync("int-1", id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new IntegrationProcedureDetailDto(id, id, null, null, "workflow", "a", true, [], inputs, starting));

    private IRenderedComponent<ExecutionStart> Open()
    {
        var page = Render<ExecutionStart>();
        page.WaitForAssertion(() => page.FindAll("select").Should().HaveCount(3));
        page.FindAll("select")[0].Change("int-1");
        page.WaitForAssertion(() => page.FindAll("option[value=asks]").Should().ContainSingle());
        return page;
    }

    private static void Choose(IRenderedComponent<ExecutionStart> page, string procedure) => page.FindAll("select")[2].Change(procedure);

    private static void Launch(IRenderedComponent<ExecutionStart> page) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Launch").Click();
}
