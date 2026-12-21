using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Quanlyvatochucbaucu.Migrations
{
    /// <inheritdoc />
    public partial class AddPrivateAndDelegatedElection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ApprovalStatus",
                table: "Elections",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                table: "Elections",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovedBy",
                table: "Elections",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPrivate",
                table: "Elections",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "OrganizerId",
                table: "Elections",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                table: "Elections",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SubmittedForApprovalAt",
                table: "Elections",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ElectionAllowedVoters",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ElectionId = table.Column<int>(type: "int", nullable: false),
                    Identifier = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AddedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AddedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ElectionAllowedVoters", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ElectionAllowedVoters_Elections_ElectionId",
                        column: x => x.ElectionId,
                        principalTable: "Elections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Elections_OrganizerId",
                table: "Elections",
                column: "OrganizerId");

            migrationBuilder.CreateIndex(
                name: "IX_ElectionAllowedVoters_ElectionId_Identifier",
                table: "ElectionAllowedVoters",
                columns: new[] { "ElectionId", "Identifier" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Elections_AspNetUsers_OrganizerId",
                table: "Elections",
                column: "OrganizerId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Elections_AspNetUsers_OrganizerId",
                table: "Elections");

            migrationBuilder.DropTable(
                name: "ElectionAllowedVoters");

            migrationBuilder.DropIndex(
                name: "IX_Elections_OrganizerId",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "ApprovalStatus",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "ApprovedBy",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "IsPrivate",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "OrganizerId",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                table: "Elections");

            migrationBuilder.DropColumn(
                name: "SubmittedForApprovalAt",
                table: "Elections");
        }
    }
}
