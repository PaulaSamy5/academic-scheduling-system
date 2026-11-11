using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddInstitutionBranding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "institution_branding",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    university_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    faculty_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    university_logo = table.Column<byte[]>(type: "bytea", nullable: true),
                    university_logo_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    faculty_logo = table.Column<byte[]>(type: "bytea", nullable: true),
                    faculty_logo_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_institution_branding", x => x.id);
                    table.CheckConstraint("ck_institution_branding_single_row", "id = 1");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "institution_branding");
        }
    }
}
