using System.Net;
using System.Text;
using Apperture.Management.Client;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

/// <summary>Reading one item answers with what happened. It throws only when the caller cancels.</summary>
public sealed class ManagementClientItemReadTests
{
    private const string Role = """{"id":"r1","name":"Operators","description":null,"isSystemRole":false,"permissions":[],"assignmentCount":4}""";

    private static ManagementClient Client(Func<CancellationToken, Task<HttpResponseMessage>> answer) =>
        new(new HttpClient(new Handler(answer)) { BaseAddress = new Uri("https://api.example/api/") });

    private static ManagementClient Client(HttpStatusCode status, string body) =>
        Client(_ => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));

    [Fact]
    public async Task A_found_item_is_returned()
    {
        var read = await Client(HttpStatusCode.OK, Role).GetRoleAsync("r1");

        read.IsFound.Should().BeTrue();
        read.Item!.Name.Should().Be("Operators");
        read.Error.Should().BeNull();
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, ItemReadStatus.Missing)]
    [InlineData(HttpStatusCode.Forbidden, ItemReadStatus.Forbidden)]
    [InlineData(HttpStatusCode.Unauthorized, ItemReadStatus.Failed)]
    [InlineData(HttpStatusCode.InternalServerError, ItemReadStatus.Failed)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ItemReadStatus.Failed)]
    public async Task A_refusal_or_failure_is_an_outcome(HttpStatusCode status, ItemReadStatus expected)
    {
        var read = await Client(status, "{}").GetRoleAsync("r1");

        read.Status.Should().Be(expected);
        read.Item.Should().BeNull();
        read.IsFound.Should().BeFalse();
    }

    [Fact]
    public async Task An_unreadable_answer_is_a_failure() =>
        (await Client(HttpStatusCode.OK, "<html>").GetRoleAsync("r1")).Status.Should().Be(ItemReadStatus.Failed);

    [Fact]
    public async Task A_network_fault_is_a_failure_that_keeps_its_cause()
    {
        var fault = new HttpRequestException("refused");

        var read = await Client(_ => throw fault).GetRoleAsync("r1");

        read.Status.Should().Be(ItemReadStatus.Failed);
        read.Error.Should().BeSameAs(fault);
    }

    [Fact]
    public async Task A_timeout_is_a_failure() =>
        (await Client(_ => throw new TaskCanceledException("timed out")).GetRoleAsync("r1")).Status.Should().Be(ItemReadStatus.Failed);

    [Fact]
    public async Task A_cancelled_caller_still_gets_the_cancellation()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var client = Client(async token =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage();
        });

        await client.Invoking(c => c.GetRoleAsync("r1", cancelled.Token)).Should().ThrowAsync<OperationCanceledException>();
    }

    private sealed class Handler(Func<CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            answer(cancellationToken);
    }
}
