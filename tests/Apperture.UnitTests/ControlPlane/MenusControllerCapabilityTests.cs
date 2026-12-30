using System.Reflection;
using Apperture.ControlPlane.Security.Models;
using Apperture.Management.Api.Controllers;
using Apperture.Management.Ui.Shared;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ControlPlane;

/// <summary>
/// <see cref="MenusController.HasCapability"/> hides an entry whose token it does not know. These tests keep every
/// defined token mapped, so an omitted mapping fails here instead of hiding an entry from everyone.
/// </summary>
public sealed class MenusControllerCapabilityTests
{
    private static OperatorCapabilitiesDto Caps(bool connectorDefinitions, bool notificationDefinitions) =>
        new(false, false, false, false, false,
            CanViewConnectorDefinitions: connectorDefinitions,
            CanViewNotificationDefinitions: notificationDefinitions);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void ViewComponents_is_either_family_read_capability(bool connectorDefinitions, bool notificationDefinitions, bool expected)
    {
        MenusController.HasCapability(Caps(connectorDefinitions, notificationDefinitions), DomainMenuCapabilityTokens.ViewComponents)
            .Should().Be(expected);
    }

    [Fact]
    public void ViewComponents_is_hidden_without_any_capability()
    {
        // An operator with no capabilities at all must not see the Catalog leaf.
        MenusController.HasCapability(Caps(false, false), DomainMenuCapabilityTokens.ViewComponents).Should().BeFalse();
    }

    [Fact]
    public void Every_defined_menu_capability_token_is_explicitly_mapped()
    {
        var everything = AllCapabilities();
        var tokens = DefinedTokens();

        tokens.Should().NotBeEmpty();
        foreach (var token in tokens)
        {
            MenusController.HasCapability(everything, token)
                .Should().BeTrue("token '{0}' must be mapped to a capability, or its entry is hidden from everyone", token);
            MenusController.HasCapability(Caps(false, false), token)
                .Should().BeFalse("token '{0}' must depend on a capability", token);
        }
    }

    /// <summary>Each capability alone opens only its own entries, so a token mapped to the wrong one fails here.</summary>
    [Fact]
    public void Each_capability_allows_only_its_own_tokens()
    {
        var expected = new Dictionary<string, string[]>
        {
            [nameof(OperatorCapabilitiesDto.CanViewAudit)] = [DomainMenuCapabilityTokens.ViewAudit],
            [nameof(OperatorCapabilitiesDto.CanViewIntegrations)] = [DomainMenuCapabilityTokens.ViewIntegrations],
            [nameof(OperatorCapabilitiesDto.CanViewConnections)] = [DomainMenuCapabilityTokens.ViewConnections],
            [nameof(OperatorCapabilitiesDto.CanViewGovernance)] = [DomainMenuCapabilityTokens.ViewGovernance],
            [nameof(OperatorCapabilitiesDto.CanViewManagedContacts)] = [DomainMenuCapabilityTokens.ViewManagedContacts],
            [nameof(OperatorCapabilitiesDto.CanViewNotificationDefinitions)] =
                [DomainMenuCapabilityTokens.ViewNotificationDefinitions, DomainMenuCapabilityTokens.ViewComponents],
            [nameof(OperatorCapabilitiesDto.CanViewConnectorDefinitions)] = [DomainMenuCapabilityTokens.ViewComponents],
            [nameof(OperatorCapabilitiesDto.CanViewPlatformSettings)] = [DomainMenuCapabilityTokens.ViewPlatformSettings],
            [nameof(OperatorCapabilitiesDto.CanManageModules)] = [DomainMenuCapabilityTokens.ManageModules],
            [nameof(OperatorCapabilitiesDto.CanViewAuthConfiguration)] = [DomainMenuCapabilityTokens.ViewAuthConfiguration],
            [nameof(OperatorCapabilitiesDto.CanManageSchedules)] = [DomainMenuCapabilityTokens.ManageSchedules],
        };
        var tokens = DefinedTokens();
        var capabilities = CapabilityNames();
        capabilities.Should().Contain(expected.Keys);

        foreach (var capability in capabilities)
        {
            var held = Capabilities(name => name == capability);
            tokens.Where(token => MenusController.HasCapability(held, token))
                .Should().BeEquivalentTo(expected.GetValueOrDefault(capability, []), "only '{0}' is held", capability);
        }
    }

    [Fact]
    public void Unknown_token_is_denied_even_with_every_capability()
    {
        MenusController.HasCapability(AllCapabilities(), "NotARealToken").Should().BeFalse();
    }

    /// <summary>Capabilities with every flag on, so a new flag is covered without editing this test.</summary>
    private static OperatorCapabilitiesDto AllCapabilities() => Capabilities(_ => true);

    private static OperatorCapabilitiesDto Capabilities(Func<string, bool> isHeld)
    {
        var constructor = Constructor();
        var arguments = constructor.GetParameters()
            .Select(p => p.ParameterType == typeof(bool) ? isHeld(p.Name!) : p.HasDefaultValue ? p.DefaultValue : null)
            .ToArray();
        return (OperatorCapabilitiesDto)constructor.Invoke(arguments);
    }

    private static List<string> CapabilityNames() =>
        Constructor().GetParameters().Where(p => p.ParameterType == typeof(bool)).Select(p => p.Name!).ToList();

    private static ConstructorInfo Constructor() =>
        typeof(OperatorCapabilitiesDto).GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();

    private static List<string> DefinedTokens() =>
        typeof(DomainMenuCapabilityTokens)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f is { IsLiteral: true, FieldType: var t } && t == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
}
