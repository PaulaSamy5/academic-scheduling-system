using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffAvailability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "availability_status",
                table: "staff_members",
                type: "character varying(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "NotSet");

            migrationBuilder.CreateTable(
                name: "staff_available_days",
                columns: table => new
                {
                    staff_member_id = table.Column<int>(type: "integer", nullable: false),
                    day = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_available_days", x => new { x.staff_member_id, x.day });
                    table.CheckConstraint("ck_staff_available_days_day", "day IN ('Saturday', 'Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday')");
                    table.ForeignKey(
                        name: "fk_staff_available_days_staff_staff_member_id",
                        column: x => x.staff_member_id,
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "staff_available_days");

            migrationBuilder.DropColumn(
                name: "availability_status",
                table: "staff_members");
        }
    }
}
