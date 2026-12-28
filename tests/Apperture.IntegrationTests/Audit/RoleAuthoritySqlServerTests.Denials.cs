using System.Text.Json;
using Apperture.Core.Domain.Identity;
using FluentAssertions;
using Xunit;
using static Apperture.IntegrationTests.Audit.RoleAuthorityWorld;

namespace Apperture.IntegrationTests.Audit;

// IAM-10.3, A10.3.3 on SQL Server: a refused request for a permission that is not Standard leaves exactly one row, whether the check
// before the unit refused it or the decision under the locks did, and the row survives the unit's rollback.
public sealed partial class RoleAuthoritySqlServerTests
{
    private static (string? Permission, string? Sensitivity, string? Reason) Denial(Dictionary<string, object?> row)
    {
        using var json = JsonDocument.Parse(row["Details"]!.ToString()!);
        string? Field(string name) => json.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
        return (Field("permission"), Field("sensitivity"), Field("reason"));
    }

    [Theory]
    [MemberData(nameof(BothModes))]
    public async Task A_request_refused_before_the_unit_leaves_one_row_and_a_refused_read_leaves_none(bool rcsi)
    {
        var world = World(rcsi);
        var actor = await world.NewUserAsync("denied", await world.NewRoleAsync("reader", P));
        var target = await world.NewRoleAsync("target", P);
        var user = await world.NewUserAsync("user");
        await using var db = world.Scratch.NewDb();
        var service = world.Service(db, actor);

        await FluentActions.Awaiting(() => service.GetRolesAsync().AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();
        (await world.DenialRowsAsync(actor)).Should().BeEmpty("user.read is Standard");

        await FluentActions.Awaiting(() => service.AssignRoleAsync(new UserId(user), new RoleId(target)).AsTask()).Should().ThrowAsync<UnauthorizedAccessException>();

        Denial((await world.DenialRowsAsync(actor)).Should().ContainSingle().Subject)
            .Should().Be(("role.assign@Role:instance", "critical", "not_granted"));
        (await world.AssignmentExistsAsync(user, target)).Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(BothModes))]
    public async Task A_request_the_locked_decision_refuses_leaves_one_row_that_survives_the_rollback(bool rcsi)
    {
        var world = World(rcsi);
        // The check before the unit is switched off: the grant was there then, and is not under the locks.
        var actor = await world.NewUserAsync("raced", await world.NewRoleAsync("reader", P));
        var target = await world.NewRoleAsync("target", P);
        var user = await world.NewUserAsync("user");
        await using var db = world.Scratch.NewDb();

        await FluentActions.Awaiting(() => world.Service(db, actor, advisoryAllowsAll: true).AssignRoleAsync(new UserId(user), new RoleId(target)).AsTask())
            .Should().ThrowAsync<UnauthorizedAccessException>();

        Denial((await world.DenialRowsAsync(actor)).Should().ContainSingle().Subject)
            .Should().Be(("role.assign@Role:instance", "critical", "not_granted"));
        (await world.AssignmentExistsAsync(user, target)).Should().BeFalse();
        _output.WriteLine(world.Scratch.ExecutionMarker);
    }

    [Theory]
    [MemberData(nameof(BothModes))]
    public async Task An_allowed_request_and_a_rule_refusal_leave_no_authorization_denial(bool rcsi)
    {
        var world = World(rcsi);
        var actor = await world.NewUserAsync("assigner", await world.NewRoleAsync("assigner", RoleAssign, P));
        var within = await world.NewRoleAsync("within", P);
        var beyond = await world.NewRoleAsync("beyond", P, Q);
        var user = await world.NewUserAsync("user");
        await using var db = world.Scratch.NewDb();

        await world.Service(db, actor).AssignRoleAsync(new UserId(user), new RoleId(within));
        await FluentActions.Awaiting(() => world.Service(db, actor).AssignRoleAsync(new UserId(user), new RoleId(beyond)).AsTask())
            .Should().ThrowAsync<Exception>();

        (await world.DenialRowsAsync(actor)).Should().BeEmpty("the caller holds the permission; the rule refusal has its own row");
        (await world.AuditRowsAsync("governance.role.assignment_rejected", user)).Should().Be(1);
    }
}
