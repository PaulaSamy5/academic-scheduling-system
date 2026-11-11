using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStaffGroupLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "course_year_staff_groups",
                columns: table => new
                {
                    course_year_staff_id = table.Column<int>(type: "integer", nullable: false),
                    group_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_course_year_staff_groups", x => new { x.course_year_staff_id, x.group_id });
                    table.ForeignKey(
                        name: "fk_course_year_staff_groups_course_year_staff_course_year_staf",
                        column: x => x.course_year_staff_id,
                        principalTable: "course_year_staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_course_year_staff_groups_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "offering_staff_groups",
                columns: table => new
                {
                    offering_staff_id = table.Column<int>(type: "integer", nullable: false),
                    group_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_offering_staff_groups", x => new { x.offering_staff_id, x.group_id });
                    table.ForeignKey(
                        name: "fk_offering_staff_groups_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_offering_staff_groups_offering_staff_offering_staff_id",
                        column: x => x.offering_staff_id,
                        principalTable: "offering_staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_course_year_staff_groups_group_id",
                table: "course_year_staff_groups",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_offering_staff_groups_group_id",
                table: "offering_staff_groups",
                column: "group_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "course_year_staff_groups");

            migrationBuilder.DropTable(
                name: "offering_staff_groups");
        }
    }
}
