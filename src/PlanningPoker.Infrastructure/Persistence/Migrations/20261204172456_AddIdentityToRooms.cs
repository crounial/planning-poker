using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlanningPoker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIdentityToRooms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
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

            migrationBuilder.AddColumn<Guid>(
                name: "CreatedByUserId",
                table: "Rooms",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "UserId",
                table: "Participants",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FacilitatorChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RoomId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    FromParticipantId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ToParticipantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ByParticipantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FacilitatorChanges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FacilitatorChanges_Rooms_RoomId",
                        column: x => x.RoomId,
                        principalTable: "Rooms",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Rooms_CreatedByUserId",
                table: "Rooms",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_Participants_RoomId_DisplayName",
                table: "Participants",
                columns: new[] { "RoomId", "DisplayName" });

            migrationBuilder.CreateIndex(
                name: "IX_Participants_RoomId_Facilitator",
                table: "Participants",
                column: "RoomId",
                unique: true,
                filter: "[Role] = N'Facilitator'");

            migrationBuilder.CreateIndex(
                name: "IX_Participants_RoomId_UserId",
                table: "Participants",
                columns: new[] { "RoomId", "UserId" },
                unique: true,
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Participants_UserId",
                table: "Participants",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_FacilitatorChanges_RoomId_At",
                table: "FacilitatorChanges",
                columns: new[] { "RoomId", "At" });

            migrationBuilder.AddForeignKey(
                name: "FK_Participants_Users_UserId",
                table: "Participants",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Rooms_Users_CreatedByUserId",
                table: "Rooms",
                column: "CreatedByUserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Participants_Users_UserId",
                table: "Participants");

            migrationBuilder.DropForeignKey(
                name: "FK_Rooms_Users_CreatedByUserId",
                table: "Rooms");

            migrationBuilder.DropTable(
                name: "FacilitatorChanges");

            migrationBuilder.DropIndex(
                name: "IX_Rooms_CreatedByUserId",
                table: "Rooms");

            migrationBuilder.DropIndex(
                name: "IX_Participants_RoomId_DisplayName",
                table: "Participants");

            migrationBuilder.DropIndex(
                name: "IX_Participants_RoomId_Facilitator",
                table: "Participants");

            migrationBuilder.DropIndex(
                name: "IX_Participants_RoomId_UserId",
                table: "Participants");

            migrationBuilder.DropIndex(
                name: "IX_Participants_UserId",
                table: "Participants");

            migrationBuilder.DropColumn(
                name: "CreatedByUserId",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "UserId",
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

            // The old tokens are gone for good. Give every row a distinct unusable hash so the unique index can come back.
            migrationBuilder.Sql(
                "UPDATE Participants SET TokenHash = LOWER(CONVERT(char(64), HASHBYTES('SHA2_256', CONVERT(varchar(36), Id)), 2))");

            // Names were allowed to repeat while this migration was applied: undoing it fails if some now do.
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
    }
}
