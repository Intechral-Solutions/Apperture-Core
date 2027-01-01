using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Apperture.Persistence.SqlServer.Migrations;

/// <summary>
/// INP-1.3: a saved setting may be a list or a table, so its value is no longer limited to 512 characters.
/// </summary>
/// <remarks>
/// <para><b>What it does.</b> Changes <c>ValueJson</c> of <c>PlatformSettingValues</c> from <c>nvarchar(512)</c> to <c>nvarchar(max)</c>.</para>
/// <para><b>Data.</b> Every saved value stays as it is.</para>
/// <para><b>Rollback.</b> <c>Down</c> fails, and changes nothing, while a longer value is saved. Reset or shorten those settings first.</para>
/// </remarks>
[DbContext(typeof(AppertureDbContext))]
[Migration(MigrationId)]
public partial class Inp13_SettingValueSize : Migration
{
    public const string MigrationId = "20261231200000_Inp13_SettingValueSize";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AlterColumn<string>(
            name: "ValueJson", table: "PlatformSettingValues", type: "nvarchar(max)", nullable: false,
            oldClrType: typeof(string), oldType: "nvarchar(512)", oldMaxLength: 512);

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AlterColumn<string>(
            name: "ValueJson", table: "PlatformSettingValues", type: "nvarchar(512)", maxLength: 512, nullable: false,
            oldClrType: typeof(string), oldType: "nvarchar(max)");
}
