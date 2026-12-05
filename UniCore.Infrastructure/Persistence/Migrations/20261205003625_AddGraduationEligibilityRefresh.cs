using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGraduationEligibilityRefresh : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EligibilityUpdatedAt",
                schema: "graduation",
                table: "GraduationApplications",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsEligible",
                schema: "graduation",
                table: "GraduationApplications",
                type: "bit",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EligibilityUpdatedAt",
                schema: "graduation",
                table: "GraduationApplications");

            migrationBuilder.DropColumn(
                name: "IsEligible",
                schema: "graduation",
                table: "GraduationApplications");
        }
    }
}
