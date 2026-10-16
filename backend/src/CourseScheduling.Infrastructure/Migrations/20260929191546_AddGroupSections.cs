using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddGroupSections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_groups_academic_year_id_program_id_specialization_id_level_",
                table: "groups");

            migrationBuilder.AddColumn<int>(
                name: "section_id",
                table: "groups",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "group_sections",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    academic_year_id = table.Column<int>(type: "integer", nullable: false),
                    program_id = table.Column<int>(type: "integer", nullable: false),
                    specialization_id = table.Column<int>(type: "integer", nullable: true),
                    level = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_group_sections", x => x.id);
                    table.CheckConstraint("ck_group_sections_level", "level BETWEEN 1 AND 4");
                    table.CheckConstraint("ck_group_sections_specialization_needs_program", "specialization_id IS NULL OR program_id IS NOT NULL");
                    table.ForeignKey(
                        name: "fk_group_sections_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_group_sections_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_group_sections_specializations_specialization_id",
                        column: x => x.specialization_id,
                        principalTable: "specializations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_groups_academic_year_id_program_id_specialization_id_level_",
                table: "groups",
                columns: new[] { "academic_year_id", "program_id", "specialization_id", "level", "section_id", "name" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_groups_section_id",
                table: "groups",
                column: "section_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_sections_academic_year_id_program_id_specialization_i",
                table: "group_sections",
                columns: new[] { "academic_year_id", "program_id", "specialization_id", "level", "name" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_group_sections_program_id",
                table: "group_sections",
                column: "program_id");

            migrationBuilder.CreateIndex(
                name: "ix_group_sections_specialization_id",
                table: "group_sections",
                column: "specialization_id");

            migrationBuilder.AddForeignKey(
                name: "fk_groups_sections_section_id",
                table: "groups",
                column: "section_id",
                principalTable: "group_sections",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_groups_sections_section_id",
                table: "groups");

            migrationBuilder.DropTable(
                name: "group_sections");

            migrationBuilder.DropIndex(
                name: "ix_groups_academic_year_id_program_id_specialization_id_level_",
                table: "groups");

            migrationBuilder.DropIndex(
                name: "ix_groups_section_id",
                table: "groups");

            migrationBuilder.DropColumn(
                name: "section_id",
                table: "groups");

            migrationBuilder.CreateIndex(
                name: "ix_groups_academic_year_id_program_id_specialization_id_level_",
                table: "groups",
                columns: new[] { "academic_year_id", "program_id", "specialization_id", "level", "name" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }
    }
}
