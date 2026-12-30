using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Apperture.Persistence.SqlServer.Migrations;

/// <summary>
/// INP-1.2: a schedule names its procedure and holds what was entered for it, and a start request records where each value came from.
/// </summary>
/// <remarks>
/// <para><b>What it does.</b> Adds <c>ProcedureId</c> and <c>InputsJson</c> to <c>ScheduleDefinitions</c>, and <c>InputSourcesJson</c> to
/// <c>WorkflowStartRequests</c> and <c>OperationStartRequests</c>. Every column may be empty. Nothing else changes.</para>
/// <para><b>Data.</b> Existing schedules keep an empty procedure, because only the modules know which procedures start a target. A schedule
/// whose target one procedure starts runs as that procedure. One whose target several procedures start is held until someone chooses. One
/// whose procedure has a required input is held until it is filled in. Existing runs show no sources.</para>
/// <para><b>Upgrade.</b> Stop the workers first. An earlier worker starts a schedule without its procedure and inputs.</para>
/// <para><b>Rollback.</b> Stop the workers, then <c>Down</c> drops the columns, and with them the chosen procedures and entered values.</para>
/// </remarks>
[DbContext(typeof(AppertureDbContext))]
[Migration(MigrationId)]
public partial class Inp12_OneLaunchPath : Migration
{
    public const string MigrationId = "20261230120000_Inp12_OneLaunchPath";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "ProcedureId", table: "ScheduleDefinitions", type: "nvarchar(128)", maxLength: 128, nullable: true);
        migrationBuilder.AddColumn<string>(name: "InputsJson", table: "ScheduleDefinitions", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "InputSourcesJson", table: "WorkflowStartRequests", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "InputSourcesJson", table: "OperationStartRequests", type: "nvarchar(max)", nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "ProcedureId", table: "ScheduleDefinitions");
        migrationBuilder.DropColumn(name: "InputsJson", table: "ScheduleDefinitions");
        migrationBuilder.DropColumn(name: "InputSourcesJson", table: "WorkflowStartRequests");
        migrationBuilder.DropColumn(name: "InputSourcesJson", table: "OperationStartRequests");
    }
}
