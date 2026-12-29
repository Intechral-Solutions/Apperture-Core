using System.Data;
using Apperture.Connectors.CampusNexus;
using Apperture.ModuleSdk.Integration.Configuration;

namespace Proof.CampusNexus.StudentReview;

/// <summary>The connections each Student Review integration needs.</summary>
public sealed class ProofConnections
{
    [Connection(
        Name = ProofCampusNexusStudentReviewConstants.SlotCnsApi,
        Label = "Campus Nexus API",
        Help = "Campus Nexus OData API client for student review sync.",
        Kind = ConnectionCapabilityKinds.HttpApi,
        Verification = ConnectionVerificationExpectation.Advisory)]
    public required ICampusNexusApiClient CnsApi { get; init; }

    [Connection(
        Name = ProofCampusNexusStudentReviewConstants.SlotIntegrationDb,
        Label = "Integration database",
        Help = "SQL database for proof student review persistence.",
        Kind = ConnectionCapabilityKinds.RelationalDb,
        Verification = ConnectionVerificationExpectation.Advisory)]
    public required IDbConnection IntegrationDb { get; init; }
}

internal static class ProofIntegrationConfiguration
{
    internal static IntegrationConfiguration Create() => IntegrationConfiguration.Empty
        .WithConnections<ProofConnections>()
        .ForProcedure(ProofCampusNexusStudentReviewConstants.ProcedureSyncRecentStudents, needs => needs
            .Connection<ProofConnections>(c => c.CnsApi)
            .Connection<ProofConnections>(c => c.IntegrationDb));
}
