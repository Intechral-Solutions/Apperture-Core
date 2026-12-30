using System.Net;
using System.Net.Http.Headers;
using Apperture.Management.Client;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

/// <summary>What the schedule pages send, and what they show when the API refuses.</summary>
public sealed class ManagementClientScheduleInputsTests
{
    private const string Saved = """{"id":"s1","name":"n","recurrenceExpression":"0 0 * * *","timeZone":"UTC","enabled":true,"targetJobType":0,"version":1}""";

    private static readonly Dictionary<string, object?> Inputs = new() { ["name"] = "Ada", ["rows"] = 5L };

    [Fact]
    public async Task Every_way_to_save_a_schedule_sends_its_procedure_and_inputs()
    {
        var bodies = new List<string>();
        var client = CreateClient(new FuncHandler(request =>
        {
            bodies.Add(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult());
            return JsonResponse(HttpStatusCode.OK, Saved);
        }));

        await client.CreateIntegrationScheduleAsync("int-1", new CreateIntegrationScheduleRequest("n", "0 0 * * *", ProcedureId: "p1", Inputs: Inputs));
        await client.CreateScheduleAsync(new CreateScheduleRequest("n", "0 0 * * *", IntegrationId: "int-1", ProcedureId: "p1", Inputs: Inputs));
        await client.UpdateScheduleAsync("s1", new UpdateScheduleRequest(ProcedureId: "p1", Inputs: Inputs));

        bodies.Should().HaveCount(3).And.OnlyContain(b => b.Contains("\"procedureId\":\"p1\"") && b.Contains("\"inputs\":{\"name\":\"Ada\",\"rows\":5}"));
    }

    /// <summary>Without the null, clearing a field on the page would change nothing.</summary>
    [Fact]
    public async Task A_removed_input_is_sent_as_null()
    {
        var body = "";
        var client = CreateClient(new FuncHandler(request =>
        {
            body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            return JsonResponse(HttpStatusCode.OK, Saved);
        }));

        await client.UpdateScheduleAsync("s1", new UpdateScheduleRequest(Inputs: new Dictionary<string, object?> { ["rows"] = null }));

        body.Should().Contain("\"inputs\":{\"rows\":null}");
    }

    [Theory]
    [InlineData("""{"errors":["Name is required."]}""")]
    [InlineData("""{"error":"Name is required."}""")]
    public async Task Inputs_that_do_not_fit_are_reported_with_the_reason(string body)
    {
        var client = CreateClient(new FuncHandler(_ => JsonResponse(HttpStatusCode.BadRequest, body)));

        foreach (var save in new Func<Task>[]
        {
            () => client.CreateIntegrationScheduleAsync("int-1", new CreateIntegrationScheduleRequest("n", "0 0 * * *")),
            () => client.CreateScheduleAsync(new CreateScheduleRequest("n", "0 0 * * *")),
            () => client.UpdateScheduleAsync("s1", new UpdateScheduleRequest()),
        })
        {
            (await save.Should().ThrowAsync<ScheduleValidationException>()).Which.Errors.Should().Equal("Name is required.");
        }
    }

    [Fact]
    public async Task A_missing_permission_to_start_is_reported_with_the_reason()
    {
        var client = CreateClient(new FuncHandler(_ => JsonResponse(HttpStatusCode.Forbidden, """{"error":"You need permission to start this procedure."}""")));

        foreach (var save in new Func<Task>[]
        {
            () => client.UpdateScheduleAsync("s1", new UpdateScheduleRequest(Enabled: true)),
            () => client.EnableScheduleAsync("s1"),
        })
        {
            var refused = (await save.Should().ThrowAsync<HttpRequestException>()).Which;
            refused.StatusCode.Should().Be(HttpStatusCode.Forbidden);
            refused.Message.Should().Be("You need permission to start this procedure.");
        }
    }

    private static ManagementClient CreateClient(HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://localhost/api/") });

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string content)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent(content) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return response;
    }

    private sealed class FuncHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public FuncHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(_respond(request));
    }
}
