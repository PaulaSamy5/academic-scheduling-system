using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SpecializationBelongsToDepartment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A specialization now belongs to a Department (group_sections row). Rows created before this change
            // belong to a Program only, and which Department they should go to can't be guessed — so rather than
            // inventing or deleting anything, stop here (the migration runs in a transaction and rolls back).
            migrationBuilder.Sql(@"
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM specializations) THEN
                        RAISE EXCEPTION 'Cannot add departments to specializations: % existing specialization(s) belong to a Program only. Delete them (or re-create them inside a Department) and run the migration again.',
                            (SELECT COUNT(*) FROM specializations);
                    END IF;
                END $$;");

            migrationBuilder.DropIndex(
                name: "ix_specializations_program_id_name",
                table: "specializations");

            migrationBuilder.AddColumn<int>(
                name: "section_id",
                table: "specializations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "ix_specializations_program_id",
                table: "specializations",
                column: "program_id");

            migrationBuilder.CreateIndex(
                name: "ix_specializations_section_id_name",
                table: "specializations",
                columns: new[] { "section_id", "name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_specializations_sections_section_id",
                table: "specializations",
                column: "section_id",
                principalTable: "group_sections",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_specializations_sections_section_id",
                table: "specializations");

            migrationBuilder.DropIndex(
                name: "ix_specializations_program_id",
                table: "specializations");

            migrationBuilder.DropIndex(
                name: "ix_specializations_section_id_name",
                table: "specializations");

            migrationBuilder.DropColumn(
                name: "section_id",
                table: "specializations");

            migrationBuilder.CreateIndex(
                name: "ix_specializations_program_id_name",
                table: "specializations",
                columns: new[] { "program_id", "name" },
                unique: true);
        }
    }
}
