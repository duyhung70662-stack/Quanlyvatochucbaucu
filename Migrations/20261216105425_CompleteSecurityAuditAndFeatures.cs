using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Quanlyvatochucbaucu.Migrations
{
    /// <inheritdoc />
    public partial class CompleteSecurityAuditAndFeatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Candidates_ElectionId",
                table: "Candidates");

            migrationBuilder.AddColumn<bool>(
                name: "HideLiveResultsUntilClosed",
                table: "Elections",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.DropPrimaryKey(
                name: "PK_AnonymousVotes",
                table: "AnonymousVotes");

            migrationBuilder.DropColumn(
                name: "Id",
                table: "AnonymousVotes");

            migrationBuilder.AddColumn<Guid>(
                name: "Id",
                table: "AnonymousVotes",
                type: "uniqueidentifier",
                nullable: false,
                defaultValueSql: "NEWID()");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AnonymousVotes",
                table: "AnonymousVotes",
                column: "Id");

            migrationBuilder.CreateTable(
                name: "AuditLogs",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ActorId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    ActorEmail = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Action = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    EntityId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Details = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    IpAddress = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_VoterTurnouts_ReceiptCode",
                table: "VoterTurnouts",
                column: "ReceiptCode",
                unique: true);

            if (migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.SqlServer")
            {
                migrationBuilder.Sql(@"
                    ;WITH DuplicateOrders AS (
                        SELECT Id, ElectionId, DisplayOrder,
                               ROW_NUMBER() OVER (PARTITION BY ElectionId, DisplayOrder ORDER BY Id) AS Rn,
                               MAX(DisplayOrder) OVER (PARTITION BY ElectionId) AS MaxOrd
                        FROM Candidates
                    )
                    UPDATE c
                    SET c.DisplayOrder = d.MaxOrd + d.Rn - 1
                    FROM Candidates c
                    INNER JOIN DuplicateOrders d ON c.Id = d.Id
                    WHERE d.Rn > 1;
                ");
            }

            migrationBuilder.CreateIndex(
                name: "IX_Candidates_ElectionId_DisplayOrder",
                table: "Candidates",
                columns: new[] { "ElectionId", "DisplayOrder" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditLogs_CreatedAt",
                table: "AuditLogs",
                column: "CreatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_VoterTurnouts_ReceiptCode",
                table: "VoterTurnouts");

            migrationBuilder.DropIndex(
                name: "IX_Candidates_ElectionId_DisplayOrder",
                table: "Candidates");

            migrationBuilder.DropColumn(
                name: "HideLiveResultsUntilClosed",
                table: "Elections");

            migrationBuilder.DropPrimaryKey(
                name: "PK_AnonymousVotes",
                table: "AnonymousVotes");

            migrationBuilder.DropColumn(
                name: "Id",
                table: "AnonymousVotes");

            migrationBuilder.AddColumn<int>(
                name: "Id",
                table: "AnonymousVotes",
                type: "int",
                nullable: false)
                .Annotation("SqlServer:Identity", "1, 1");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AnonymousVotes",
                table: "AnonymousVotes",
                column: "Id");

            migrationBuilder.CreateIndex(
                name: "IX_Candidates_ElectionId",
                table: "Candidates",
                column: "ElectionId");
        }
    }
}
