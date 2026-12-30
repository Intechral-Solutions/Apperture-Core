namespace Apperture.ModuleSdk.Integration.Configuration;

/// <summary>
/// The settings of the integration that the current step runs for. A step reads them from its context
/// (<c>context.ReadSettingsAsync&lt;T&gt;()</c>); this is for a service that a step calls.
/// </summary>
public interface IIntegrationSettingsAccessor
{
    /// <summary>
    /// The saved settings as the class that describes them, or as another class that names only some of them. A setting that was
    /// never saved has the default its module declares.
    /// </summary>
    /// <exception cref="IntegrationConfigurationException">A saved value breaks its rules, or a required setting is missing. The message names every such setting.</exception>
    ValueTask<T> ReadAsync<T>(CancellationToken cancellationToken = default)
        where T : class;
}
