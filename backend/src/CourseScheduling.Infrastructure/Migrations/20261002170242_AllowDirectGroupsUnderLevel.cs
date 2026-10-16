using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowDirectGroupsUnderLevel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_groups_placement_requires_section",
                table: "groups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_groups_specialization_needs_program",
                table: "groups");

            migrationBuilder.AddCheckConstraint(
                name: "ck_groups_specialization_needs_section",
                table: "groups",
                sql: "specialization_id IS NULL OR section_id IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_groups_specialization_needs_section",
                table: "groups");

            migrationBuilder.AddCheckConstraint(
                name: "ck_groups_placement_requires_section",
                table: "groups",
                sql: "(program_id IS NULL) = (section_id IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_groups_specialization_needs_program",
                table: "groups",
                sql: "specialization_id IS NULL OR program_id IS NOT NULL");
        }
    }
}
