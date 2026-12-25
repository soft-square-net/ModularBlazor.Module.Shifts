using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class ParentShift : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ParentShiftId",
                schema: "shifts",
                table: "shifts",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_shifts_ParentShiftId",
                schema: "shifts",
                table: "shifts",
                column: "ParentShiftId");

            migrationBuilder.AddForeignKey(
                name: "FK_shifts_shifts_ParentShiftId",
                schema: "shifts",
                table: "shifts",
                column: "ParentShiftId",
                principalSchema: "shifts",
                principalTable: "shifts",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_shifts_shifts_ParentShiftId",
                schema: "shifts",
                table: "shifts");

            migrationBuilder.DropIndex(
                name: "IX_shifts_ParentShiftId",
                schema: "shifts",
                table: "shifts");

            migrationBuilder.DropColumn(
                name: "ParentShiftId",
                schema: "shifts",
                table: "shifts");
        }
    }
}
