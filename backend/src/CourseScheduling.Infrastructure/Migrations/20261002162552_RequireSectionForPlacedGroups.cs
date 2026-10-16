using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RequireSectionForPlacedGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_group_sections_specializations_specialization_id",
                table: "group_sections");

            migrationBuilder.DropIndex(
                name: "ix_group_sections_academic_year_id_program_id_specialization_i",
                table: "group_sections");

            migrationBuilder.DropIndex(
                name: "ix_group_sections_specialization_id",
                table: "group_sections");

            migrationBuilder.DropCheckConstraint(
                name: "ck_group_sections_specialization_needs_program",
                table: "group_sections");

            migrationBuilder.DropColumn(
                name: "specialization_id",
                table: "group_sections");

            migrationBuilder.AddCheckConstraint(
                name: "ck_groups_placement_requires_section",
                table: "groups",
                sql: "(program_id IS NULL) = (section_id IS NULL)");

            migrationBuilder.CreateIndex(
                name: "ix_group_sections_academic_year_id_program_id_level_name",
                table: "group_sections",
                columns: new[] { "academic_year_id", "program_id", "level", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_groups_placement_requires_section",
                table: "groups");

            migrationBuilder.DropIndex(
                name: "ix_group_sections_academic_year_id_program_id_level_name",
                table: "group_sections");

            migrationBuilder.AddColumn<int>(
                name: "specialization_id",
                table: "group_sections",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_group_sections_academic_year_id_program_id_specialization_i",
                table: "group_sections",
                columns: new[] { "academic_year_id", "program_id", "specialization_id", "level", "name" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_group_sections_specialization_id",
                table: "group_sections",
                column: "specialization_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_group_sections_specialization_needs_program",
                table: "group_sections",
                sql: "specialization_id IS NULL OR program_id IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_group_sections_specializations_specialization_id",
                table: "group_sections",
                column: "specialization_id",
                principalTable: "specializations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
