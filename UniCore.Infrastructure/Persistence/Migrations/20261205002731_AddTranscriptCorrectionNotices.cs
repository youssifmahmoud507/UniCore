using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace UniCore.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTranscriptCorrectionNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "TranscriptCorrectionNotices",
                schema: "transcript",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TranscriptSnapshotId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StudentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GradeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceEventId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OldPercentage = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    OldLetter = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    NewPercentage = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    NewLetter = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TranscriptCorrectionNotices", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TranscriptCorrectionNotices_StudentId_GradeId",
                schema: "transcript",
                table: "TranscriptCorrectionNotices",
                columns: new[] { "StudentId", "GradeId" });

            migrationBuilder.CreateIndex(
                name: "IX_TranscriptCorrectionNotices_TranscriptSnapshotId_SourceEventId",
                schema: "transcript",
                table: "TranscriptCorrectionNotices",
                columns: new[] { "TranscriptSnapshotId", "SourceEventId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TranscriptCorrectionNotices",
                schema: "transcript");
        }
    }
}
