using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSessionRoomStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sessions_online_room",
                table: "sessions");

            migrationBuilder.AddColumn<string>(
                name: "room_status",
                table: "sessions",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "Confirmed");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sessions_online_room",
                table: "sessions",
                sql: "(is_online AND room_id IS NULL AND room_status = 'Confirmed') OR (NOT is_online AND room_id IS NOT NULL AND room_status IN ('Confirmed', 'NeedsReview')) OR (NOT is_online AND room_id IS NULL AND room_status = 'Tba')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_sessions_online_room",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "room_status",
                table: "sessions");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sessions_online_room",
                table: "sessions",
                sql: "(is_online AND room_id IS NULL) OR (NOT is_online AND room_id IS NOT NULL)");
        }
    }
}
