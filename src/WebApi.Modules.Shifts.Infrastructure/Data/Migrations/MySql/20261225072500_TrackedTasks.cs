using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class TrackedTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "shifts_tracked_tasks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Module = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Type = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ItemId = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    Titles = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    UnitId = table.Column<Guid>(type: "char(36)", nullable: true),
                    ChangedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: true),
                    Revision = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shifts_tracked_tasks", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "shifts_tracked_task_steps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    StateKey = table.Column<string>(type: "varchar(230)", maxLength: 230, nullable: false),
                    State = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    AssigneeKind = table.Column<string>(type: "varchar(16)", maxLength: 16, nullable: true),
                    AssigneeId = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    StartedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    DueAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    TaskId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_shifts_tracked_task_steps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_shifts_tracked_task_steps_shifts_tracked_tasks_TaskId",
                        column: x => x.TaskId,
                        principalTable: "shifts_tracked_tasks",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_tracked_task_steps_AssigneeId_StartedAt",
                table: "shifts_tracked_task_steps",
                columns: new[] { "AssigneeId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_shifts_tracked_task_steps_StartedAt",
                table: "shifts_tracked_task_steps",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_tracked_task_steps_TaskId",
                table: "shifts_tracked_task_steps",
                column: "TaskId");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_tracked_tasks_TenantId",
                table: "shifts_tracked_tasks",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_shifts_tracked_tasks_TenantId_Module_Type_ItemId",
                table: "shifts_tracked_tasks",
                columns: new[] { "TenantId", "Module", "Type", "ItemId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shifts_tracked_task_steps");

            migrationBuilder.DropTable(
                name: "shifts_tracked_tasks");
        }
    }
}
