using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlanningPoker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRoomCurrentStoryId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CurrentStoryId",
                table: "Rooms",
                type: "uniqueidentifier",
                nullable: true);

            // Existing rooms used "first voting story, else last revealed". Keep that as the selected story.
            migrationBuilder.Sql("""
                UPDATE Rooms
                SET CurrentStoryId = (
                    SELECT TOP (1) s.Id
                    FROM Stories AS s
                    WHERE s.RoomId = Rooms.Id AND s.Status = N'Voting'
                    ORDER BY s.SortOrder, s.CreatedAt);
                UPDATE Rooms
                SET CurrentStoryId = (
                    SELECT TOP (1) s.Id
                    FROM Stories AS s
                    WHERE s.RoomId = Rooms.Id AND s.Status = N'Revealed'
                    ORDER BY s.SortOrder DESC, s.CreatedAt DESC)
                WHERE CurrentStoryId IS NULL;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Rooms_CurrentStoryId",
                table: "Rooms",
                column: "CurrentStoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Rooms_Stories_CurrentStoryId",
                table: "Rooms",
                column: "CurrentStoryId",
                principalTable: "Stories",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Rooms_Stories_CurrentStoryId",
                table: "Rooms");

            migrationBuilder.DropIndex(
                name: "IX_Rooms_CurrentStoryId",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "CurrentStoryId",
                table: "Rooms");
        }
    }
}
