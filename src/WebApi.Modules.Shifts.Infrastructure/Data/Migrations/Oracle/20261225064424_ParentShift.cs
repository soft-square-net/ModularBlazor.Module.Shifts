using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ParentShift : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ParentShiftId",
                table: "shifts_shifts",
                type: "NUMBER(10)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_shifts_shifts_ParentShiftId",
                table: "shifts_shifts",
                column: "ParentShiftId");

            migrationBuilder.AddForeignKey(
                name: "FK_shifts_shifts_shifts_shifts_ParentShiftId",
                table: "shifts_shifts",
                column: "ParentShiftId",
                principalTable: "shifts_shifts",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_shifts_shifts_shifts_shifts_ParentShiftId",
                table: "shifts_shifts");

            migrationBuilder.DropIndex(
                name: "IX_shifts_shifts_ParentShiftId",
                table: "shifts_shifts");

            migrationBuilder.DropColumn(
                name: "ParentShiftId",
                table: "shifts_shifts");
        }
    }
}
