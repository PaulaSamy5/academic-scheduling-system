using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AllowNewcomersLevel : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_offering_audiences_level",
                table: "offering_audiences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_lecture_split_plans_level",
                table: "lecture_split_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_groups_level",
                table: "groups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_group_sections_level",
                table: "group_sections");

            migrationBuilder.AddCheckConstraint(
                name: "ck_offering_audiences_level",
                table: "offering_audiences",
                sql: "level IS NULL OR level BETWEEN 0 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "ck_lecture_split_plans_level",
                table: "lecture_split_plans",
                sql: "level BETWEEN 0 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "ck_groups_level",
                table: "groups",
                sql: "level IS NULL OR level BETWEEN 0 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "ck_group_sections_level",
                table: "group_sections",
                sql: "level BETWEEN 0 AND 4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_offering_audiences_level",
                table: "offering_audiences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_lecture_split_plans_level",
                table: "lecture_split_plans");

            migrationBuilder.DropCheckConstraint(
                name: "ck_groups_level",
                table: "groups");

            migrationBuilder.DropCheckConstraint(
                name: "ck_group_sections_level",
                table: "group_sections");

            migrationBuilder.AddCheckConstraint(
                name: "ck_offering_audiences_level",
                table: "offering_audiences",
                sql: "level IS NULL OR level BETWEEN 1 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "ck_lecture_split_plans_level",
                table: "lecture_split_plans",
                sql: "level BETWEEN 1 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "ck_groups_level",
                table: "groups",
                sql: "level IS NULL OR level BETWEEN 1 AND 4");

            migrationBuilder.AddCheckConstraint(
                name: "ck_group_sections_level",
                table: "group_sections",
                sql: "level BETWEEN 1 AND 4");
        }
    }
}
