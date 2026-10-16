using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MakeOfferingAudienceProgramOptional : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "program_id",
                table: "offering_audiences",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddCheckConstraint(
                name: "ck_offering_audiences_common_no_specialization",
                table: "offering_audiences",
                sql: "program_id IS NOT NULL OR specialization_id IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_offering_audiences_common_requires_level",
                table: "offering_audiences",
                sql: "program_id IS NOT NULL OR level IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_offering_audiences_common_no_specialization",
                table: "offering_audiences");

            migrationBuilder.DropCheckConstraint(
                name: "ck_offering_audiences_common_requires_level",
                table: "offering_audiences");

            migrationBuilder.AlterColumn<int>(
                name: "program_id",
                table: "offering_audiences",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
