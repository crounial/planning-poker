using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlanningPoker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGitHubIssueStories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "ExternalKey",
                table: "Stories",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "BodyTruncated",
                table: "Stories",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "BodyVersion",
                table: "Stories",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "FetchStatus",
                table: "Stories",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FetchedAt",
                table: "Stories",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "FetchedByUserId",
                table: "Stories",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "GitHubIssueId",
                table: "Stories",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GitHubOwner",
                table: "Stories",
                type: "nvarchar(39)",
                maxLength: 39,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GitHubRepo",
                table: "Stories",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "HasBody",
                table: "Stories",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "IssueEtag",
                table: "Stories",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IssueKind",
                table: "Stories",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IssueNumber",
                table: "Stories",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "IssueState",
                table: "Stories",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "IssueUpdatedAt",
                table: "Stories",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "Stories",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Manual");

            migrationBuilder.CreateTable(
                name: "StoryBodies",
                columns: table => new
                {
                    StoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Html = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoryBodies", x => x.StoryId);
                    table.ForeignKey(
                        name: "FK_StoryBodies_Stories_StoryId",
                        column: x => x.StoryId,
                        principalTable: "Stories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Stories_RoomId_GitHubIssueId",
                table: "Stories",
                columns: new[] { "RoomId", "GitHubIssueId" },
                unique: true,
                filter: "[GitHubIssueId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StoryBodies");

            migrationBuilder.DropIndex(
                name: "IX_Stories_RoomId_GitHubIssueId",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "BodyTruncated",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "BodyVersion",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "FetchStatus",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "FetchedAt",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "FetchedByUserId",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "GitHubIssueId",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "GitHubOwner",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "GitHubRepo",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "HasBody",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "IssueEtag",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "IssueKind",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "IssueNumber",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "IssueState",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "IssueUpdatedAt",
                table: "Stories");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Stories");

            migrationBuilder.AlterColumn<string>(
                name: "ExternalKey",
                table: "Stories",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200,
                oldNullable: true);
        }
    }
}
