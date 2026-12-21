using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Quanlyvatochucbaucu.Migrations
{
    /// <inheritdoc />
    public partial class AddElectionRoomPasscode : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "RoomPasscode",
                table: "Elections",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RoomPasscode",
                table: "Elections");
        }
    }
}
