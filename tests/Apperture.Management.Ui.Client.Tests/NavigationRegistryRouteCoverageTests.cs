using System.Reflection;
using Apperture.Management.Ui.Client.Services;
using Apperture.Management.Ui.Shared.Navigation;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>Every page address in the client is in the navigation page list, and nothing else is.</summary>
public sealed class NavigationRegistryRouteCoverageTests
{
    [Fact]
    public void Page_list_and_page_addresses_are_the_same()
    {
        var declared = typeof(DomainMenuService).Assembly.GetTypes()
            .SelectMany(t => t.GetCustomAttributes<RouteAttribute>(inherit: false))
            .Select(r => r.Template)
            .ToList();

        declared.Should().NotBeEmpty();
        NavigationRegistry.Pages.Select(p => p.RoutePattern).Should().BeEquivalentTo(
            declared,
            "each page address needs an entry in NavigationRegistry.Pages.cs, and an entry needs a page");
    }
}
