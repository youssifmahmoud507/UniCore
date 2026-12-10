using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Grades_AcademicSemesterId_Status",
                schema: "grading",
                table: "Grades",
                columns: new[] { "AcademicSemesterId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_AttendanceSessions_Status_ClosedAt",
                schema: "attendance",
                table: "AttendanceSessions",
                columns: new[] { "Status", "ClosedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Grades_AcademicSemesterId_Status",
                schema: "grading",
                table: "Grades");

            migrationBuilder.DropIndex(
                name: "IX_AttendanceSessions_Status_ClosedAt",
                schema: "attendance",
                table: "AttendanceSessions");
        }
    }
}
