using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class TrackedTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tracked_tasks",
                schema: "shifts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Module = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ItemId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Titles = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    UnitId = table.Column<Guid>(type: "uuid", nullable: true),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: true),
                    Revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tracked_tasks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "tracked_task_steps",
                schema: "shifts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    StateKey = table.Column<string>(type: "character varying(230)", maxLength: 230, nullable: false),
                    State = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    AssigneeKind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    AssigneeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TaskId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tracked_task_steps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_tracked_task_steps_tracked_tasks_TaskId",
                        column: x => x.TaskId,
                        principalSchema: "shifts",
                        principalTable: "tracked_tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_tracked_task_steps_AssigneeId_StartedAt",
                schema: "shifts",
                table: "tracked_task_steps",
                columns: new[] { "AssigneeId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_tracked_task_steps_StartedAt",
                schema: "shifts",
                table: "tracked_task_steps",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_tracked_task_steps_TaskId",
                schema: "shifts",
                table: "tracked_task_steps",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "IX_tracked_tasks_TenantId",
                schema: "shifts",
                table: "tracked_tasks",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_tracked_tasks_TenantId_Module_Type_ItemId",
                schema: "shifts",
                table: "tracked_tasks",
                columns: new[] { "TenantId", "Module", "Type", "ItemId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "tracked_task_steps",
                schema: "shifts");

            migrationBuilder.DropTable(
                name: "tracked_tasks",
                schema: "shifts");
        }
    }
}
