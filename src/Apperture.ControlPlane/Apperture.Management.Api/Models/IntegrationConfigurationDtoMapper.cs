using Apperture.Core.Application.Integration;
using Apperture.ModuleSdk.Integration.Configuration;
using Apperture.Shared.Kernel.Inputs;

namespace Apperture.Management.Api.Models;

internal static class IntegrationConfigurationDtoMapper
{
    public static IntegrationConfigurationDeclarationsDto ToDto(string moduleId, IntegrationConfiguration configuration) =>
        new(
            moduleId,
            configuration.Settings.Fields.Select(ToSettingDto).ToList(),
            configuration.Connections.Select(ToConnectionDto).ToList(),
            configuration.Procedures.Select(ToProcedureDto).ToList());

    public static IntegrationProcedureReadinessDto ToProcedureReadinessDto(IntegrationReadinessProjection readiness) =>
        new(
            readiness.IsRunnable,
            readiness.BlockingIssueCount,
            readiness.AdvisoryIssueCount,
            readiness.Issues.Select(ToIssueDto).ToList());

    private static IntegrationSettingDeclarationDto ToSettingDto(InputField setting, int index) =>
        new(
            setting.Name,
            setting.Label ?? setting.Name,
            setting.Help ?? "",
            setting.Type.Token(),
            setting.Required,
            setting.Type == InputType.Secret,
            index + 1);

    private static IntegrationConnectionRequirementDto ToConnectionDto(ConnectionRequirement connection) =>
        new(
            connection.Name,
            connection.Label,
            connection.Help,
            connection.Required,
            connection.Kind,
            ResolveCapabilityLabel(connection),
            connection.ContractType,
            connection.Verification.ToString());

    internal static string ResolveCapabilityLabel(ConnectionRequirement connection) =>
        connection.Kind switch
        {
            ConnectionCapabilityKinds.HttpApi => "HTTP API",
            ConnectionCapabilityKinds.RelationalDb => "Relational database",
            ConnectionCapabilityKinds.Sftp => "SFTP",
            _ => connection.Label,
        };

    private static IntegrationProcedureRequirementDto ToProcedureDto(ProcedureNeeds needs) =>
        new(needs.ProcedureId, needs.Settings, needs.Connections);

    private static IntegrationReadinessIssueDto ToIssueDto(IntegrationReadinessIssue issue) =>
        new(
            issue.Code,
            issue.Message,
            issue.SlotName,
            issue.BindingId,
            issue.ConnectionId,
            issue.Severity);
}
