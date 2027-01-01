using System.Linq;
using Apperture.Core.Application.Notifications;
using Apperture.Core.Domain.Notifications;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Apperture.Persistence.SqlServer.Migrations;

/// <summary>
/// NAV-2.8: a notification stores the item it opens instead of an address, and a template names what to open instead of writing one.
/// </summary>
/// <remarks>
/// <para><b>What it does.</b> Adds <c>TargetType</c>, <c>TargetId</c> and <c>TargetView</c> to <c>NotificationInstances</c> and drops
/// <c>RenderedActionUrl</c>. Replaces <c>actionUrl</c> with <c>target</c> in the templates of <c>NotificationDefinitions</c>.</para>
/// <para><b>Data.</b> An address becomes a target only when it is exactly the address of an item's page. Every other address is cleared,
/// including one that leads outside the application, and that notification then opens its own page or the inbox. A template address becomes
/// a target only when it holds the id of the event's own run, integration or schedule. The number converted and cleared is printed. The
/// built-in template for a missing run is written again in full. A template that is not strict JSON is left as it is: its address is no
/// longer read, and saving the template asks for its removal.</para>
/// <para><b>Requirements.</b> SQL Server 2017 or later, and database compatibility level 130 or higher.</para>
/// <para><b>Upgrade.</b> Stop the hosts first. An earlier host reads the dropped column.</para>
/// <para><b>Rollback.</b> <c>Down</c> restores the empty column and drops the targets. Addresses do not come back, so an earlier release
/// opens these notifications at their own page or the inbox. Templates keep their targets, which an earlier release does not read, so what
/// it sends afterwards has no link either. Restore the backup to keep the addresses.</para>
/// </remarks>
[DbContext(typeof(AppertureDbContext))]
[Migration(MigrationId)]
public partial class Nav28_NotificationTargets : Migration
{
    public const string MigrationId = "20261231160000_Nav28_NotificationTargets";

    /// <summary>The item pages of this release: what comes before the id, what comes after it, and the item type and view they show.</summary>
    private static readonly (string Before, string After, string Type, string View)[] ItemPages =
    [
        ("/integrations/", "", "integration", null),
        ("/integrations/", "/settings", "integration", "configuration"),
        ("/integrations/", "/connections", "integration", "connections"),
        ("/integrations/", "/schedules", "integration", "schedules"),
        ("/integrations/", "/runs", "integration", "runs"),
        ("/integrations/", "/notifications", "integration", "notifications"),
        ("/integrations/", "/schedule-diagnostics", "integration", "schedule-diagnostics"),
        ("/runs/", "", "run", null),
        ("/schedules/", "", "schedule", null),
        ("/connections/", "", "connection", null),
        ("/modules/", "", "module", null),
        ("/runtimes/", "/controls/shutdown/requests", "runtime_instance", null),
        ("/config/applications/", "", "application", null),
        ("/config/governance/roles/", "", "role", null),
        ("/config/governance/users/", "", "user", null),
        ("/config/governance/users/", "/role-derived-access", "user", "role-derived-access"),
        ("/config/notifications/definitions/", "", "notification_definition", null),
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "TargetType", table: "NotificationInstances", type: "nvarchar(64)", maxLength: 64, nullable: true);
        migrationBuilder.AddColumn<string>(name: "TargetId", table: "NotificationInstances", type: "nvarchar(128)", maxLength: 128, nullable: true);
        migrationBuilder.AddColumn<string>(name: "TargetView", table: "NotificationInstances", type: "nvarchar(64)", maxLength: 64, nullable: true);

        migrationBuilder.Sql($"""
            UPDATE [NotificationDefinitions]
            SET [TemplateJson] = {N(ExpectedRunMissingNotificationDefinitionSeed.TemplateJson)}, [UpdatedAtUtc] = SYSUTCDATETIME()
            WHERE [Id] = {N(NotificationDefinitionIds.PlatformScheduleExpectedRunMissing)}
              AND [Origin] = {N(NotificationDefinitionOrigins.PlatformBuiltIn)};
            """);
        migrationBuilder.Sql(ConvertTemplates());
        migrationBuilder.Sql(ConvertInstances());

        migrationBuilder.DropColumn(name: "RenderedActionUrl", table: "NotificationInstances");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "RenderedActionUrl", table: "NotificationInstances", type: "nvarchar(2048)", maxLength: 2048, nullable: true);
        migrationBuilder.DropColumn(name: "TargetType", table: "NotificationInstances");
        migrationBuilder.DropColumn(name: "TargetId", table: "NotificationInstances");
        migrationBuilder.DropColumn(name: "TargetView", table: "NotificationInstances");
    }

    private static string N(string value) => value is null ? "NULL" : $"N'{value.Replace("'", "''")}'";

    /// <summary>
    /// Finds <c>actionUrl</c> at the top of each template and in each of its variants, in any letter case, as the reader accepted it.
    /// A variant whose own address is cleared gets the source <c>none</c>, so that it does not start to open the template's target.
    /// </summary>
    private static string ConvertTemplates()
    {
        var pages = string.Join(",\n    ", ItemPages
            .Where(p => p.Type is "run" or "integration" or "schedule")
            .Select(p => $"({N($"{p.Before}{{{{{p.Type}.id}}}}{p.After}")}, {N(p.Type)}, {N(p.View)})"));

        return $$$"""
            DECLARE @Pages TABLE ([Address] nvarchar(400) NOT NULL, [Source] nvarchar(64) NOT NULL, [ViewName] nvarchar(64) NULL);
            INSERT INTO @Pages VALUES
                {{{pages}}};

            DECLARE @Found TABLE (
                [Row] int IDENTITY PRIMARY KEY, [DefinitionId] nvarchar(64) NOT NULL, [Parent] nvarchar(4000) NOT NULL,
                [Address] nvarchar(max) NULL);
            WITH [Templates] AS (
                SELECT [Id], CASE WHEN ISJSON([TemplateJson]) = 1 THEN [TemplateJson] ELSE N'{}' END AS [Json]
                FROM [NotificationDefinitions])
            INSERT INTO @Found ([DefinitionId], [Parent], [Address])
            SELECT t.[Id], N'$', p.[value]
            FROM [Templates] t
            CROSS APPLY OPENJSON(t.[Json]) p
            WHERE p.[key] COLLATE Latin1_General_100_CI_AS = N'actionUrl'
            UNION ALL
            SELECT t.[Id], N'$."' + s.[key] + N'"."' + v.[key] + N'"', p.[value]
            FROM [Templates] t
            CROSS APPLY OPENJSON(t.[Json]) s
            CROSS APPLY OPENJSON(CASE WHEN s.[type] = 5 THEN s.[value] ELSE N'{}' END) v
            CROSS APPLY OPENJSON(CASE WHEN v.[type] = 5 THEN v.[value] ELSE N'{}' END) p
            WHERE s.[key] COLLATE Latin1_General_100_CI_AS = N'variants'
              AND p.[key] COLLATE Latin1_General_100_CI_AS = N'actionUrl'
              -- A path cannot name these, and no notification kind has such a name.
              AND v.[key] NOT LIKE N'%["\]%' AND LEN(v.[key]) BETWEEN 1 AND 400;

            DECLARE @Row int = 1, @Last int = (SELECT MAX([Row]) FROM @Found), @Converted int = 0, @Cleared int = 0;
            WHILE @Row <= @Last
            BEGIN
                DECLARE @DefinitionId nvarchar(64), @Parent nvarchar(4000), @Address nvarchar(max);
                DECLARE @Object nvarchar(max), @Source nvarchar(64) = NULL, @ViewName nvarchar(64) = NULL, @Target nvarchar(max) = NULL;
                SELECT @DefinitionId = [DefinitionId], @Parent = [Parent],
                       @Address = REPLACE([Address], N' ', N'')
                FROM @Found WHERE [Row] = @Row;

                SELECT @Source = [Source], @ViewName = [ViewName] FROM @Pages
                WHERE @Address IN ([Address], N'{{instance.baseUrl}}' + [Address]);

                IF @Source IS NOT NULL
                BEGIN
                    SET @Target = N'{ "source": "' + @Source + N'"' + ISNULL(N', "view": "' + @ViewName + N'"', N'') + N' }';
                    SET @Converted += 1;
                END
                ELSE IF @Address IS NOT NULL
                BEGIN
                    IF @Parent <> N'$' SET @Target = N'{ "source": "none" }';
                    IF @Address <> N'' SET @Cleared += 1;
                END

                -- The object is written again without the address. JSON_MODIFY cannot remove it: when the address is all an object
                -- holds and the next object has one too, SQL Server also removes what lies between them.
                SELECT @Object = CASE WHEN @Parent = N'$' THEN [TemplateJson] ELSE JSON_QUERY([TemplateJson], @Parent) END
                FROM [NotificationDefinitions] WHERE [Id] = @DefinitionId;
                SELECT @Object = N'{' + ISNULL(STRING_AGG(CONVERT(nvarchar(max), N'"' + STRING_ESCAPE(p.[Name], 'json') + N'":' + p.[Json]), N','), N'') + N'}'
                FROM (
                    SELECT [key] AS [Name],
                           CASE [type] WHEN 0 THEN N'null' WHEN 1 THEN N'"' + STRING_ESCAPE([value], 'json') + N'"' ELSE [value] END AS [Json]
                    FROM OPENJSON(@Object)
                    WHERE [key] COLLATE Latin1_General_100_CI_AS NOT IN (N'actionUrl', N'target')
                    UNION ALL
                    SELECT N'target', @Target WHERE @Target IS NOT NULL
                ) p;

                UPDATE [NotificationDefinitions]
                SET [TemplateJson] = CASE WHEN @Parent = N'$' THEN @Object ELSE JSON_MODIFY([TemplateJson], @Parent, JSON_QUERY(@Object)) END,
                    [UpdatedAtUtc] = SYSUTCDATETIME()
                WHERE [Id] = @DefinitionId;

                SET @Row += 1;
            END

            PRINT CONCAT(N'Notification templates: ', @Converted, N' action addresses converted to targets, ', @Cleared, N' cleared.');
            """;
    }

    /// <summary>
    /// The base address is taken off first when the notification was rendered with it. An id with characters that an item link refuses, or
    /// with a percent sign, is not converted.
    /// </summary>
    private static string ConvertInstances()
    {
        var pages = string.Join(",\n    ", ItemPages.Select(p => $"({N(p.Before)}, {N(p.After)}, {N(p.Type)}, {N(p.View)})"));

        return $$$"""
            DECLARE @Pages TABLE (
                [Before] nvarchar(200) NOT NULL, [After] nvarchar(200) NOT NULL, [Type] nvarchar(64) NOT NULL, [ViewName] nvarchar(64) NULL);
            INSERT INTO @Pages VALUES
                {{{pages}}};

            -- Pages that sit where an id would.
            DECLARE @NotItems TABLE ([Address] nvarchar(400) NOT NULL);
            INSERT INTO @NotItems VALUES
                (N'/integrations/new'), (N'/schedules/new'), (N'/connections/new'), (N'/config/applications/new'),
                (N'/config/governance/roles/new'), (N'/config/governance/users/new'), (N'/config/governance/users/from-entra'),
                (N'/config/governance/users/requests'), (N'/config/notifications/definitions/new');

            DECLARE @Converted int, @Cleared int;
            UPDATE i
            SET [TargetType] = page.[Type], [TargetId] = page.[ItemId], [TargetView] = page.[ViewName]
            FROM [NotificationInstances] i
            CROSS APPLY (
                SELECT LTRIM(RTRIM(i.[RenderedActionUrl])) AS [Address],
                       CASE WHEN ISJSON(i.[RenderContextJson]) = 1 THEN JSON_VALUE(i.[RenderContextJson], '$."instance.baseUrl"') END AS [Base]
            ) stored
            CROSS APPLY (
                SELECT CASE WHEN LEN(stored.[Base]) > 0 AND LEFT(stored.[Address], LEN(stored.[Base]) + 1) = stored.[Base] + N'/'
                            THEN SUBSTRING(stored.[Address], LEN(stored.[Base]) + 1, 2048) ELSE stored.[Address] END AS [Path]
            ) place
            -- ABS keeps SUBSTRING valid if SQL Server evaluates it for a row the conditions below leave out.
            CROSS APPLY (
                SELECT p.[Type], p.[ViewName],
                       SUBSTRING(place.[Path], LEN(p.[Before]) + 1, ABS(LEN(place.[Path]) - LEN(p.[Before]) - LEN(p.[After]))) AS [ItemId]
                FROM @Pages p
                WHERE LEN(place.[Path]) > LEN(p.[Before]) + LEN(p.[After])
                  AND LEFT(place.[Path], LEN(p.[Before])) = p.[Before]
                  AND RIGHT(place.[Path], LEN(p.[After])) = p.[After]
            ) page
            WHERE LEN(page.[ItemId]) <= 128
              AND page.[ItemId] NOT LIKE N'%[/\?#:%]%'
              AND page.[ItemId] NOT LIKE N'%..%' AND page.[ItemId] <> N'.'
              AND page.[ItemId] NOT LIKE N'%[' + NCHAR(1) + N'- ]%' COLLATE Latin1_General_BIN2
              AND NOT EXISTS (SELECT 1 FROM @NotItems n WHERE n.[Address] = place.[Path]);
            SET @Converted = @@ROWCOUNT;

            SELECT @Cleared = COUNT(*) FROM [NotificationInstances]
            WHERE [TargetType] IS NULL AND LTRIM(RTRIM([RenderedActionUrl])) <> N'';

            PRINT CONCAT(N'Notifications: ', @Converted, N' action addresses converted to targets, ', @Cleared, N' cleared.');
            """;
    }
}
