using System.Data;
using Apperture.Connectors.CampusNexus;
using Apperture.Connectors.Sftp;
using Apperture.ModuleSdk.Integration.Configuration;

namespace Unisa.CampusNexus.PaymentPlans;

/// <summary>The connections each payment plan integration needs.</summary>
public sealed class UnisaPaymentPlanConnections
{
    [Connection(
        Name = UnisaCampusNexusPaymentPlansConstants.SlotCnsApi,
        Label = "Campus Nexus API",
        Help = "Campus Nexus API client for payment plan sync.",
        Kind = ConnectionCapabilityKinds.HttpApi,
        Verification = ConnectionVerificationExpectation.Advisory)]
    public required ICampusNexusApiClient CnsApi { get; init; }

    [Connection(
        Name = UnisaCampusNexusPaymentPlansConstants.SlotSftp,
        Label = "SFTP",
        Help = "SFTP file client for inbound payment plan file download.",
        Kind = ConnectionCapabilityKinds.Sftp,
        Verification = ConnectionVerificationExpectation.Advisory)]
    public required ISftpFileClient Sftp { get; init; }

    [Connection(
        Name = UnisaCampusNexusPaymentPlansConstants.SlotIntegrationDb,
        Label = "Integration database",
        Help = "SQL database for UNISA payment plan mapping and import state.",
        Kind = ConnectionCapabilityKinds.RelationalDb,
        Verification = ConnectionVerificationExpectation.Advisory)]
    public required IDbConnection IntegrationDb { get; init; }
}

internal static class UnisaIntegrationConfiguration
{
    internal static IntegrationConfiguration Create() => IntegrationConfiguration.Empty
        .WithConnections<UnisaPaymentPlanConnections>()
        .ForProcedure(UnisaCampusNexusPaymentPlansConstants.ProcedureProcessDailyFiles, needs => needs
            .Connection<UnisaPaymentPlanConnections>(c => c.CnsApi)
            .Connection<UnisaPaymentPlanConnections>(c => c.Sftp)
            .Connection<UnisaPaymentPlanConnections>(c => c.IntegrationDb))
        .ForProcedure(UnisaCampusNexusPaymentPlansConstants.ProcedureProcessTransFiles, needs => needs
            .Connection<UnisaPaymentPlanConnections>(c => c.CnsApi)
            .Connection<UnisaPaymentPlanConnections>(c => c.IntegrationDb));
}
