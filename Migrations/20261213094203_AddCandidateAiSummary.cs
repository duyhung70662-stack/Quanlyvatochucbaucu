using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Quanlyvatochucbaucu.Migrations
{
    /// <inheritdoc />
    public partial class AddCandidateAiSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AiSummary",
                table: "Candidates",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "AiSummaryUpdatedAt",
                table: "Candidates",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AiSummary",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "AiSummaryUpdatedAt",
                table: "Candidates");
        }
    }
}
