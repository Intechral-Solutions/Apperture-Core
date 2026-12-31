using Apperture.Management.Ui.Client.Molecules;
using Bunit;
using Bunit.TestDoubles;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Apperture.Management.Ui.Client.Tests;

/// <summary>Leaving a form asks first, and only when something would be lost.</summary>
public sealed class UnsavedChangesGuardTests : BunitContext
{
    private bool _dirty = true;

    public UnsavedChangesGuardTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Navigation.NavigateTo("/form");
    }

    private NavigationManager Navigation => Services.GetRequiredService<NavigationManager>();

    private string Path => new Uri(Navigation.Uri).PathAndQuery;

    [Fact]
    public void Leaving_with_unsaved_values_asks_and_staying_keeps_the_page()
    {
        var guard = ShowGuard();

        guard.InvokeAsync(() => Navigation.NavigateTo("/other"));

        Path.Should().Be("/form");
        guard.Find("[data-testid=confirm-cancel]").Click();
        Path.Should().Be("/form");
        guard.FindAll("[data-testid=confirm-cancel]").Should().BeEmpty();
    }

    [Fact]
    public void Leaving_on_purpose_goes_where_the_operator_was_going()
    {
        var guard = ShowGuard();
        guard.InvokeAsync(() => Navigation.NavigateTo("/other?from=x"));

        guard.Find("[data-testid=confirm-accept]").Click();

        Path.Should().Be("/other?from=x");
    }

    /// <summary>The router keeps the same page, and so the same guard, when only the item in the address differs.</summary>
    [Fact]
    public void The_next_item_on_the_same_page_is_guarded_again()
    {
        var guard = ShowGuard();
        guard.InvokeAsync(() => Navigation.NavigateTo("/form/b"));
        guard.Find("[data-testid=confirm-accept]").Click();
        Path.Should().Be("/form/b");

        guard.InvokeAsync(() => Navigation.NavigateTo("/form/c"));

        Path.Should().Be("/form/b");
        guard.FindAll("[data-testid=confirm-cancel]").Should().ContainSingle();
    }

    [Fact]
    public void A_form_that_was_saved_is_left_without_a_question()
    {
        var guard = ShowGuard();
        // The page saves and moves on in one go, before it is drawn again.
        _dirty = false;

        guard.InvokeAsync(() => Navigation.NavigateTo("/other"));

        Path.Should().Be("/other");
    }

    [Fact]
    public void A_page_may_change_its_own_address()
    {
        var guard = ShowGuard();

        guard.InvokeAsync(() => Navigation.NavigateTo("/form?context=shared"));

        Path.Should().Be("/form?context=shared");
    }

    private IRenderedComponent<UnsavedChangesGuard> ShowGuard() => Render<UnsavedChangesGuard>(p => p.Add(g => g.HasChanges, () => _dirty));
}
