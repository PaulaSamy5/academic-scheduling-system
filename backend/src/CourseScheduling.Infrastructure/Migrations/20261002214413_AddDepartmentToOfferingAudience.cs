using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDepartmentToOfferingAudience : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_offering_audiences_offering_id_program_id_specialization_id",
                table: "offering_audiences");

            migrationBuilder.AddColumn<int>(
                name: "section_id",
                table: "offering_audiences",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_offering_audiences_offering_id_program_id_specialization_id",
                table: "offering_audiences",
                columns: new[] { "offering_id", "program_id", "specialization_id", "section_id", "level" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_offering_audiences_section_id",
                table: "offering_audiences",
                column: "section_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_offering_audiences_common_no_section",
                table: "offering_audiences",
                sql: "program_id IS NOT NULL OR section_id IS NULL");

            migrationBuilder.AddForeignKey(
                name: "fk_offering_audiences_sections_section_id",
                table: "offering_audiences",
                column: "section_id",
                principalTable: "group_sections",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_offering_audiences_sections_section_id",
                table: "offering_audiences");

            migrationBuilder.DropIndex(
                name: "ix_offering_audiences_offering_id_program_id_specialization_id",
                table: "offering_audiences");

            migrationBuilder.DropIndex(
                name: "ix_offering_audiences_section_id",
                table: "offering_audiences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_offering_audiences_common_no_section",
                table: "offering_audiences");

            migrationBuilder.DropColumn(
                name: "section_id",
                table: "offering_audiences");

            migrationBuilder.CreateIndex(
                name: "ix_offering_audiences_offering_id_program_id_specialization_id",
                table: "offering_audiences",
                columns: new[] { "offering_id", "program_id", "specialization_id", "level" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);
        }
    }
}
