using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Migrations.Oracle
{
    /// <summary>
    /// Data only: tenant-wide manager, desk and editor roles whose permissions are still a seeded default get
    /// <c>content.richtext.full</c>, once. A role an admin changed, and a unit's own role, is left as it is.
    /// </summary>
    public partial class RichTextRoleDefaults : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            Upgrade(migrationBuilder, "manager",
                """["content.accept","content.assign","content.return","content.transfer"]""",
                """["content.accept","content.assign","content.return","content.richtext.full","content.transfer"]""");
            Upgrade(migrationBuilder, "desk",
                """["content.publish","content.publish-override","content.return"]""",
                """["content.publish","content.publish-override","content.return","content.richtext.full"]""");
            // A tenant seeded before the desk got content.publish-override.
            Upgrade(migrationBuilder, "desk",
                """["content.publish","content.return"]""",
                """["content.publish","content.return","content.richtext.full"]""");
            Upgrade(migrationBuilder, "editor",
                """["content.review"]""",
                """["content.review","content.richtext.full"]""");
        }

        private static void Upgrade(MigrationBuilder migrationBuilder, string key, string from, string to) =>
            migrationBuilder.Sql($@"UPDATE ""shifts_shift_roles"" SET ""Permissions"" = N'{to}' WHERE ""Key"" = N'{key}' AND ""UnitId"" IS NULL AND ""Permissions"" = N'{from}'");

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing: an upgraded row cannot be told from one an admin or a new seed wrote, and an older version
            // reads the extra permission without harm.
        }
    }
}
