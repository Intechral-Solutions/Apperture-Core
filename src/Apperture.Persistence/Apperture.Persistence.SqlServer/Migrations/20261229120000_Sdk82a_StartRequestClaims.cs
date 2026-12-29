using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Apperture.Persistence.SqlServer.Migrations;

/// <summary>
/// SDK-8.2a: every claim on a start request gets a generation number and an expiry of its own, so a worker that lost its claim cannot
/// save anything and a claim can be renewed while a step runs.
/// </summary>
/// <remarks>
/// <para><b>What it does.</b> Adds <c>ClaimGeneration</c> (0 for existing rows) and <c>ClaimExpiresAt</c> (null for existing rows) to
/// <c>WorkflowStartRequests</c> and <c>OperationStartRequests</c>. Nothing else changes.</para>
/// <para><b>Data.</b> A request that was running when the workers were stopped has no expiry, so the first worker of this release takes it.
/// Earlier releases saved no progress until a run ended, so that run starts from its first step.</para>
/// <para><b>Upgrade.</b> Stop every worker first. An earlier worker does not raise the generation, so the two must not run together.</para>
/// <para><b>Rollback.</b> Stop every worker, then <c>Down</c> drops the columns. It also removes the recorded attempts of the step each
/// unfinished run is at: an earlier worker always numbers its attempt as the first, which must be free. That worker takes a run left running
/// after its own 10 minutes and starts it from the saved step.</para>
/// </remarks>
[DbContext(typeof(AppertureDbContext))]
[Migration(MigrationId)]
public partial class Sdk82a_StartRequestClaims : Migration
{
    public const string MigrationId = "20261229120000_Sdk82a_StartRequestClaims";

    private static readonly string[] Tables = ["WorkflowStartRequests", "OperationStartRequests"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var table in Tables)
        {
            migrationBuilder.AddColumn<long>(name: "ClaimGeneration", table: table, type: "bigint", nullable: false, defaultValue: 0L);
            migrationBuilder.AddColumn<DateTimeOffset>(name: "ClaimExpiresAt", table: table, type: "datetimeoffset", nullable: true);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var kind in new[] { "Workflow", "Operation" })
        {
            migrationBuilder.Sql($"""
                DELETE s FROM {kind}StepInstances s
                JOIN {kind}Instances i ON i.Id = s.{kind}InstanceId
                WHERE i.Status IN (N'running', N'parked') AND s.StepName = i.CurrentStepName;
                """);
        }

        foreach (var table in Tables)
        {
            migrationBuilder.DropColumn(name: "ClaimGeneration", table: table);
            migrationBuilder.DropColumn(name: "ClaimExpiresAt", table: table);
        }
    }
}
