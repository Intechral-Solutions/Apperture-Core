using Apperture.Management.Ui.Shared;
using Apperture.Management.Ui.Shared.Models;
using FluentAssertions;
using Xunit;

namespace Apperture.Management.Ui.Shared.Tests;

/// <summary>
/// UIX-4 link-integrity contract tests for navigation helpers.
/// </summary>
public sealed class Uix4LinkIntegrityTests
{
    [Fact]
    public void Query_parameter_names_are_centralized()
    {
        AffectedRecordNavigation.GroupParam.Should().Be("group");
        AffectedRecordNavigation.ItemParam.Should().Be("item");
        AffectedRecordNavigation.SearchParam.Should().Be("q");
    }

    [Fact]
    public void Demo_customer_routes_match_helpers()
    {
        DemoCustomerUiRoutes.List.Should().Be("/business-data/customers");
        DemoCustomerUiRoutes.Detail("C-100").Should().Be("/business-data/customers/C-100");
        DemoCustomerUiRoutes.Detail("a b").Should().Be("/business-data/customers/a%20b");
    }

    [Fact]
    public void Affected_record_links_match_run_detail_route()
    {
        var href = AffectedRecordNavigation.BuildAffectedRunUrl(
            "run-1",
            "g1",
            "i1");

        href.Should().StartWith("/runs/run-1?");
        href.Should().Contain("group=g1");
        href.Should().Contain("item=i1");
    }

    [Fact]
    public void Builder_and_parser_round_trip()
    {
        var built = AffectedRecordNavigation.BuildAffectedRunUrl(
            "run-9",
            "g",
            "i",
            searchQuery: "q1");

        AffectedRecordNavigation.TryParseAffectedRecordNavigation(built, out var anchor)
            .Should().BeTrue();
        anchor.OperationGroupId.Should().Be("g");
        anchor.OperationItemId.Should().Be("i");
        anchor.SearchQuery.Should().Be("q1");
    }
}
