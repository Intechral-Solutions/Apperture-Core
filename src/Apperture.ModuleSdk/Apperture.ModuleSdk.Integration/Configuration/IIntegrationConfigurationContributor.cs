namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>A module whose integrations have settings or need connections.</summary>
public interface IIntegrationConfigurationContributor
{
    IntegrationConfiguration GetIntegrationConfiguration();
}
