using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.ModuleSdk.Integration.Readiness;
using Apperture.ModuleSdk.Integration.Testing;
using Apperture.Shared.Kernel.Inputs;
using FluentAssertions;
using Xunit;

namespace Apperture.UnitTests.ModuleSdk;

public sealed class Sdk6cSecurityReadinessTests
{
    private const string SecretPlaintext = "super-secret-api-key-value";

    private sealed class ApiKeySettings
    {
        [Input(Name = "ApiKey", Label = "API key", Help = "Sensitive API key.")]
        public SecretInput ApiKey { get; init; } = null!;
    }

    private sealed class SensitiveSettingContributor : IIntegrationConfigurationContributor
    {
        public IntegrationConfiguration GetIntegrationConfiguration() => IntegrationConfiguration.Empty.WithSettings<ApiKeySettings>();
    }

    [Fact]
    public void Readiness_messages_never_include_secret_plaintext()
    {
        var ctx = new IntegrationConfigurationTestContext()
            .WithSecret("ApiKey", SecretPlaintext);

        var readiness = ctx.EvaluateIntegration(new SensitiveSettingContributor());
        SecretLeakageAssertions.AssertSecretAbsentFromReadiness(SecretPlaintext, readiness);
    }

    [Fact]
    public void Missing_secret_readiness_uses_presence_only_language()
    {
        var readiness = new IntegrationConfigurationTestContext().EvaluateIntegration(new SensitiveSettingContributor());

        readiness.IsReady.Should().BeFalse();
        readiness.Reasons.Should().Contain(r => r.Code == ConfigurationReadinessReasonCodes.MissingSecret);
        foreach (var reason in readiness.Reasons)
            reason.Message.Should().NotContain(SecretPlaintext);
    }
}
