using Apperture.ModuleSdk.Integration.Configuration;
using FluentAssertions;
using Sample.HelloWorld;
using Sample.HelloWorld.Contracts;
using Xunit;

namespace Apperture.UnitTests.Sample;

public sealed class HelloWorldDemoIntegrationSettingsTests
{
    [Fact]
    public void HelloWorldModule_contributes_optional_integration_settings()
    {
        var module = new HelloWorldModule();
        module.Should().BeAssignableTo<IIntegrationConfigurationContributor>();

        var defs = module.GetIntegrationConfiguration().Settings.Fields;
        defs.Should().Contain(d => d.Name == HelloWorldDemoSettingKeys.EmitNotificationOnComplete);
        defs.Should().Contain(d => d.Name == HelloWorldDemoSettingKeys.GreetingPrefix);

        defs.Should().OnlyContain(d => !d.Required);

        var emit = defs.Single(d => d.Name == HelloWorldDemoSettingKeys.EmitNotificationOnComplete);
        emit.Default.Should().Be(true);
    }

    [Fact]
    public void Greet_needs_the_database_and_the_ping_does_not()
    {
        var configuration = new HelloWorldModule().GetIntegrationConfiguration();

        configuration.Connections.Should().ContainSingle().Which.Name.Should().Be("Db");
        configuration.Procedures.Single(p => p.ProcedureId == "Sample.HelloWorld.procedures.greet").Connections.Should().Equal("Db");
        configuration.Procedures.Single(p => p.ProcedureId == "Sample.HelloWorld.procedures.opPing").Connections.Should().BeEmpty();
    }
}
