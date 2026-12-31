using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Apperture.Persistence.SqlServer.Migrations;

/// <summary>
/// SDK-8.2c: a run can be held until an operator decides about an interrupted step, and a step can save data for the steps after it.
/// </summary>
/// <remarks>
/// <para><b>What it does.</b> Adds <c>HoldReason</c> to <c>OperationRuns</c>, <c>Decision</c> and <c>DecidedBy</c> to <c>WorkflowStepInstances</c> and
/// <c>OperationStepInstances</c>, and <c>SavedDataJson</c> and <c>ResultSummary</c> to <c>WorkflowStepInstances</c>. Every column may be empty.
/// Nothing else changes.</para>
/// <para><b>Data.</b> Existing rows keep empty columns. A run that was interrupted before the upgrade follows the new rules when a worker takes
/// it: unless its module says that the step may run again, it is held.</para>
/// <para><b>Upgrade.</b> Stop the workers first. An earlier worker repeats every interrupted step, and does not know a confirmed one.</para>
/// <para><b>Rollback.</b> Decide about or cancel every held run, and let the runs that were released finish. Stop the workers, then <c>Down</c>
/// drops the columns, and with them the decisions and what steps saved. An earlier version never takes a run that is still held.</para>
/// </remarks>
[DbContext(typeof(AppertureDbContext))]
[Migration(MigrationId)]
public partial class Sdk82c_HeldRuns : Migration
{
    public const string MigrationId = "20261231120000_Sdk82c_HeldRuns";

    private static readonly string[] StepTables = ["WorkflowStepInstances", "OperationStepInstances"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "HoldReason", table: "OperationRuns", type: "nvarchar(64)", maxLength: 64, nullable: true);
        foreach (var table in StepTables)
        {
            migrationBuilder.AddColumn<string>(name: "Decision", table: table, type: "nvarchar(16)", maxLength: 16, nullable: true);
            migrationBuilder.AddColumn<string>(name: "DecidedBy", table: table, type: "nvarchar(256)", maxLength: 256, nullable: true);
        }

        migrationBuilder.AddColumn<string>(name: "SavedDataJson", table: "WorkflowStepInstances", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "ResultSummary", table: "WorkflowStepInstances", type: "nvarchar(512)", maxLength: 512, nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "HoldReason", table: "OperationRuns");
        foreach (var table in StepTables)
        {
            migrationBuilder.DropColumn(name: "Decision", table: table);
            migrationBuilder.DropColumn(name: "DecidedBy", table: table);
        }

        migrationBuilder.DropColumn(name: "SavedDataJson", table: "WorkflowStepInstances");
        migrationBuilder.DropColumn(name: "ResultSummary", table: "WorkflowStepInstances");
    }
}
