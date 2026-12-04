using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlanningPoker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddParticipantTokenHashAndUniqueNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Participants_RoomId",
                table: "Participants");

            migrationBuilder.AddColumn<string>(
                name: "TokenHash",
                table: "Participants",
                type: "char(64)",
                unicode: false,
                fixedLength: true,
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Participants_RoomId_DisplayName",
                table: "Participants",
                columns: new[] { "RoomId", "DisplayName" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Participants_TokenHash",
                table: "Participants",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Participants_RoomId_DisplayName",
                table: "Participants");

            migrationBuilder.DropIndex(
                name: "IX_Participants_TokenHash",
                table: "Participants");

            migrationBuilder.DropColumn(
                name: "TokenHash",
                table: "Participants");

            migrationBuilder.CreateIndex(
                name: "IX_Participants_RoomId",
                table: "Participants",
                column: "RoomId");
        }
    }
}
