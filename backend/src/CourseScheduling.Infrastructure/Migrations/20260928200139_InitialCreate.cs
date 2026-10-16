using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "academic_years",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    start_year = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_academic_years", x => x.id);
                    table.CheckConstraint("ck_academic_years_start_year", "start_year BETWEEN 2000 AND 2200");
                });

            migrationBuilder.CreateTable(
                name: "courses",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_courses", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "programs",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_programs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rooms",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rooms", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "staff_members",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    full_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    current_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_staff_members", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "terms",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    academic_year_id = table.Column<int>(type: "integer", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_terms", x => x.id);
                    table.ForeignKey(
                        name: "fk_terms_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "specializations",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    program_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_specializations", x => x.id);
                    table.ForeignKey(
                        name: "fk_specializations_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "course_offerings",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    term_id = table.Column<int>(type: "integer", nullable: false),
                    course_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_course_offerings", x => x.id);
                    table.ForeignKey(
                        name: "fk_course_offerings_courses_course_id",
                        column: x => x.course_id,
                        principalTable: "courses",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_course_offerings_terms_term_id",
                        column: x => x.term_id,
                        principalTable: "terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "groups",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    academic_year_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    program_id = table.Column<int>(type: "integer", nullable: true),
                    specialization_id = table.Column<int>(type: "integer", nullable: true),
                    level = table.Column<int>(type: "integer", nullable: true),
                    student_count = table.Column<int>(type: "integer", nullable: true),
                    is_archived = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_groups", x => x.id);
                    table.CheckConstraint("ck_groups_level", "level IS NULL OR level BETWEEN 1 AND 4");
                    table.CheckConstraint("ck_groups_specialization_needs_program", "specialization_id IS NULL OR program_id IS NOT NULL");
                    table.CheckConstraint("ck_groups_student_count", "student_count IS NULL OR student_count > 0");
                    table.ForeignKey(
                        name: "fk_groups_academic_years_academic_year_id",
                        column: x => x.academic_year_id,
                        principalTable: "academic_years",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_groups_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_groups_specializations_specialization_id",
                        column: x => x.specialization_id,
                        principalTable: "specializations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offering_audiences",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    offering_id = table.Column<int>(type: "integer", nullable: false),
                    program_id = table.Column<int>(type: "integer", nullable: false),
                    specialization_id = table.Column<int>(type: "integer", nullable: true),
                    level = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_offering_audiences", x => x.id);
                    table.CheckConstraint("ck_offering_audiences_level", "level IS NULL OR level BETWEEN 1 AND 4");
                    table.ForeignKey(
                        name: "fk_offering_audiences_offerings_offering_id",
                        column: x => x.offering_id,
                        principalTable: "course_offerings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_offering_audiences_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_offering_audiences_specializations_specialization_id",
                        column: x => x.specialization_id,
                        principalTable: "specializations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "offering_staff",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    offering_id = table.Column<int>(type: "integer", nullable: false),
                    staff_member_id = table.Column<int>(type: "integer", nullable: false),
                    role_at_assignment = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_primary_doctor = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_offering_staff", x => x.id);
                    table.CheckConstraint("ck_offering_staff_primary_is_doctor", "NOT is_primary_doctor OR role_at_assignment = 'Doctor'");
                    table.ForeignKey(
                        name: "fk_offering_staff_offerings_offering_id",
                        column: x => x.offering_id,
                        principalTable: "course_offerings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_offering_staff_staff_staff_member_id",
                        column: x => x.staff_member_id,
                        principalTable: "staff_members",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    offering_id = table.Column<int>(type: "integer", nullable: false),
                    term_id = table.Column<int>(type: "integer", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    is_online = table.Column<bool>(type: "boolean", nullable: false),
                    day = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    start_period = table.Column<int>(type: "integer", nullable: false),
                    period_count = table.Column<int>(type: "integer", nullable: false),
                    room_id = table.Column<int>(type: "integer", nullable: true),
                    split_label = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sessions", x => x.id);
                    table.CheckConstraint("ck_sessions_online_room", "(is_online AND room_id IS NULL) OR (NOT is_online AND room_id IS NOT NULL)");
                    table.CheckConstraint("ck_sessions_period_count", "period_count >= 1");
                    table.CheckConstraint("ck_sessions_start_period", "start_period BETWEEN 1 AND 7");
                    table.CheckConstraint("ck_sessions_within_day", "start_period + period_count - 1 <= 7");
                    table.ForeignKey(
                        name: "fk_sessions_offerings_offering_id",
                        column: x => x.offering_id,
                        principalTable: "course_offerings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sessions_rooms_room_id",
                        column: x => x.room_id,
                        principalTable: "rooms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_sessions_terms_term_id",
                        column: x => x.term_id,
                        principalTable: "terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "session_groups",
                columns: table => new
                {
                    session_id = table.Column<int>(type: "integer", nullable: false),
                    group_id = table.Column<int>(type: "integer", nullable: false),
                    participation = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    part_student_count = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_session_groups", x => new { x.session_id, x.group_id });
                    table.CheckConstraint("ck_session_groups_part_count", "part_student_count IS NULL OR part_student_count > 0");
                    table.CheckConstraint("ck_session_groups_whole_has_no_count", "participation = 'Part' OR part_student_count IS NULL");
                    table.ForeignKey(
                        name: "fk_session_groups_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_session_groups_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "session_staff",
                columns: table => new
                {
                    session_id = table.Column<int>(type: "integer", nullable: false),
                    offering_staff_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_session_staff", x => new { x.session_id, x.offering_staff_id });
                    table.ForeignKey(
                        name: "fk_session_staff_offering_staff_offering_staff_id",
                        column: x => x.offering_staff_id,
                        principalTable: "offering_staff",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_session_staff_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "rooms",
                columns: new[] { "id", "code", "is_active", "type" },
                values: new object[,]
                {
                    { 1, "B01", true, "Lecture" },
                    { 2, "G01", true, "Lecture" },
                    { 3, "101", true, "Lecture" },
                    { 4, "201", true, "Lecture" },
                    { 5, "301", true, "Lecture" },
                    { 6, "103", true, "Lecture" },
                    { 7, "104", true, "Lecture" },
                    { 8, "105", true, "Lecture" },
                    { 9, "203", true, "Lecture" },
                    { 10, "204", true, "Lecture" },
                    { 11, "205", true, "Lecture" },
                    { 12, "209", true, "Lecture" },
                    { 13, "210", true, "Lecture" },
                    { 14, "211", true, "Lecture" },
                    { 15, "303", true, "Lecture" },
                    { 16, "304", true, "Lecture" },
                    { 17, "305", true, "Lecture" },
                    { 18, "309", true, "Lecture" },
                    { 19, "310", true, "Lecture" },
                    { 20, "311", true, "Lecture" },
                    { 21, "G03", true, "Lab" },
                    { 22, "G09", true, "Lab" },
                    { 23, "G12", true, "Lab" },
                    { 24, "B09", true, "Lab" },
                    { 25, "B10", true, "Lab" },
                    { 26, "B11", true, "Lab" },
                    { 27, "B04", true, "Lab" },
                    { 28, "B05", true, "Lab" },
                    { 29, "B03", true, "Lab" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_academic_years_start_year",
                table: "academic_years",
                column: "start_year",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_course_offerings_course_id",
                table: "course_offerings",
                column: "course_id");

            migrationBuilder.CreateIndex(
                name: "ix_course_offerings_term_id_course_id",
                table: "course_offerings",
                columns: new[] { "term_id", "course_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_courses_code",
                table: "courses",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_groups_academic_year_id_program_id_specialization_id_level_",
                table: "groups",
                columns: new[] { "academic_year_id", "program_id", "specialization_id", "level", "name" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_groups_program_id",
                table: "groups",
                column: "program_id");

            migrationBuilder.CreateIndex(
                name: "ix_groups_specialization_id",
                table: "groups",
                column: "specialization_id");

            migrationBuilder.CreateIndex(
                name: "ix_offering_audiences_offering_id_program_id_specialization_id",
                table: "offering_audiences",
                columns: new[] { "offering_id", "program_id", "specialization_id", "level" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_offering_audiences_program_id",
                table: "offering_audiences",
                column: "program_id");

            migrationBuilder.CreateIndex(
                name: "ix_offering_audiences_specialization_id",
                table: "offering_audiences",
                column: "specialization_id");

            migrationBuilder.CreateIndex(
                name: "ix_offering_staff_offering_id_staff_member_id",
                table: "offering_staff",
                columns: new[] { "offering_id", "staff_member_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_offering_staff_staff_member_id",
                table: "offering_staff",
                column: "staff_member_id");

            migrationBuilder.CreateIndex(
                name: "ux_offering_staff_one_primary_doctor",
                table: "offering_staff",
                column: "offering_id",
                unique: true,
                filter: "is_primary_doctor");

            migrationBuilder.CreateIndex(
                name: "ix_programs_name",
                table: "programs",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_rooms_code",
                table: "rooms",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_session_groups_group_id",
                table: "session_groups",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_session_staff_offering_staff_id",
                table: "session_staff",
                column: "offering_staff_id");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_offering_id",
                table: "sessions",
                column: "offering_id");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_room_id",
                table: "sessions",
                column: "room_id");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_term_id_day",
                table: "sessions",
                columns: new[] { "term_id", "day" });

            migrationBuilder.CreateIndex(
                name: "ix_specializations_program_id_name",
                table: "specializations",
                columns: new[] { "program_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_staff_members_email",
                table: "staff_members",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_terms_academic_year_id_type",
                table: "terms",
                columns: new[] { "academic_year_id", "type" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "offering_audiences");

            migrationBuilder.DropTable(
                name: "session_groups");

            migrationBuilder.DropTable(
                name: "session_staff");

            migrationBuilder.DropTable(
                name: "groups");

            migrationBuilder.DropTable(
                name: "offering_staff");

            migrationBuilder.DropTable(
                name: "sessions");

            migrationBuilder.DropTable(
                name: "specializations");

            migrationBuilder.DropTable(
                name: "staff_members");

            migrationBuilder.DropTable(
                name: "course_offerings");

            migrationBuilder.DropTable(
                name: "rooms");

            migrationBuilder.DropTable(
                name: "programs");

            migrationBuilder.DropTable(
                name: "courses");

            migrationBuilder.DropTable(
                name: "terms");

            migrationBuilder.DropTable(
                name: "academic_years");
        }
    }
}
