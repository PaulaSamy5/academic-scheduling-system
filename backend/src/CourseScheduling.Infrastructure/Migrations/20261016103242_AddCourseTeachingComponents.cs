using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseTeachingComponents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "components",
                table: "courses",
                type: "integer",
                maxLength: 32,
                nullable: false,
                // Courses that existed before this column keep producing all three session types (Lecture 1 + Tutorial 2 + Lab 4),
                // exactly as the system always did, so no timetable changes until a course is edited. New courses start at Lecture only.
                defaultValue: 7);

            migrationBuilder.AddCheckConstraint(
                name: "ck_courses_components",
                table: "courses",
                sql: "components IN (1, 3, 5, 7)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_courses_components",
                table: "courses");

            migrationBuilder.DropColumn(
                name: "components",
                table: "courses");
        }
    }
}
