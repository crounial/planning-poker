using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlanningPoker.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddRoomTimerState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "TimerDurationSeconds",
                table: "Rooms",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TimerEndsAt",
                table: "Rooms",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TimerRemainingSeconds",
                table: "Rooms",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TimerStatus",
                table: "Rooms",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Idle");

            migrationBuilder.CreateIndex(
                name: "IX_Rooms_RunningTimerEndsAt",
                table: "Rooms",
                column: "TimerEndsAt",
                filter: "[TimerStatus] = N'Running'");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Rooms_TimerDurationSeconds",
                table: "Rooms",
                sql: "[TimerDurationSeconds] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Rooms_TimerRemainingSeconds",
                table: "Rooms",
                sql: "[TimerRemainingSeconds] IS NULL OR [TimerRemainingSeconds] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Rooms_TimerStatus",
                table: "Rooms",
                sql: "[TimerStatus] IN (N'Idle', N'Running', N'Paused', N'Expired')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Rooms_RunningTimerEndsAt",
                table: "Rooms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Rooms_TimerDurationSeconds",
                table: "Rooms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Rooms_TimerRemainingSeconds",
                table: "Rooms");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Rooms_TimerStatus",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "TimerDurationSeconds",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "TimerEndsAt",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "TimerRemainingSeconds",
                table: "Rooms");

            migrationBuilder.DropColumn(
                name: "TimerStatus",
                table: "Rooms");
        }
    }
}
