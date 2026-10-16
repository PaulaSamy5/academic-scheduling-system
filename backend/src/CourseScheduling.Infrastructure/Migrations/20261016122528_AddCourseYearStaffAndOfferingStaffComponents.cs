using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCourseYearStaffAndOfferingStaffComponents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "components",
                table: "offering_staff",
                type: "integer",
                maxLength: 32,
                nullable: false,
                // Existing offering staff keep behaving exactly as before: a TA is a default for Tutorials and Labs (2 + 4 = 6) ...
                defaultValue: 6);

            // ... and a Doctor is the Lecture (1). Nobody is added, removed or reassigned by this.
            migrationBuilder.Sql("UPDATE offering_staff SET components = 1 WHERE role_at_assignment = 'Doctor';");

            migrationBuilder.CreateTable(
                name: "course_year_staff",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    course_id = table.Column<int>(type: "integer", nullable: false),
                    academic_year_id = table.Column<int>(type: "integer", nullable: false),
                    staff_member_id = table.Column<int>(type: "integer", nullable: false),
                    role_at_assignment = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_primary_doctor = table.Column<bool>(type: "boolean", nullable: false),
                    components = table.Column<int>(type: "integer", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_course_year_staff", x => x.id);
                    table.CheckConstraint("ck_course_year_staff_components", "(role_at_assignment = 'Doctor' AND components = 1) OR (role_at_assignment = 'TeachingAssistant' AND components IN (2, 4, 6))");
                    table.CheckConstraint("ck_course_year_staff_primary_is_doctor", "NOT is_primary_doctor OR role_at_assignment = 'Doctor'");
                    table.ForeignKey(
                        name: "fk_course_year_staff_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_course_year_staff_courses_course_id",
                        column: x => x.course_id,
                        principalTable: "courses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_course_year_staff_staff_staff_member_id",
                        column: x => x.staff_member_id,
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_offering_staff_components",
                table: "offering_staff",
                sql: "(role_at_assignment = 'Doctor' AND components = 1) OR (role_at_assignment = 'TeachingAssistant' AND components IN (2, 4, 6))");

            migrationBuilder.CreateIndex(
                name: "ix_course_year_staff_academic_year_id",
                table: "course_year_staff",
                column: "academic_year_id");

            migrationBuilder.CreateIndex(
                name: "ix_course_year_staff_course_id_academic_year_id_staff_member_id",
                table: "course_year_staff",
                columns: new[] { "course_id", "academic_year_id", "staff_member_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_course_year_staff_staff_member_id",
                table: "course_year_staff",
                column: "staff_member_id");

            migrationBuilder.CreateIndex(
                name: "ux_course_year_staff_one_primary_doctor",
                table: "course_year_staff",
                columns: new[] { "course_id", "academic_year_id" },
                unique: true,
                filter: "is_primary_doctor");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "course_year_staff");

            migrationBuilder.DropCheckConstraint(
                name: "ck_offering_staff_components",
                table: "offering_staff");

            migrationBuilder.DropColumn(
                name: "components",
                table: "offering_staff");
        }
    }
}
