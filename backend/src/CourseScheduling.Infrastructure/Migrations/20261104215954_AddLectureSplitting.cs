using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddLectureSplitting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "lecture_batch_id",
                table: "sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "lecture_split_plans",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    offering_id = table.Column<int>(type: "integer", nullable: false),
                    program_id = table.Column<int>(type: "integer", nullable: false),
                    level = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    created_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lecture_split_plans", x => x.id);
                    table.CheckConstraint("ck_lecture_split_plans_level", "level BETWEEN 1 AND 4");
                    table.ForeignKey(
                        name: "fk_lecture_split_plans_offerings_offering_id",
                        column: x => x.offering_id,
                        principalTable: "course_offerings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_lecture_split_plans_programs_program_id",
                        column: x => x.program_id,
                        principalTable: "programs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "lecture_batches",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    plan_id = table.Column<int>(type: "integer", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    label = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lecture_batches", x => x.id);
                    table.UniqueConstraint("ak_lecture_batches_plan_id_id", x => new { x.plan_id, x.id });
                    table.CheckConstraint("ck_lecture_batches_position", "position >= 1");
                    table.ForeignKey(
                        name: "fk_lecture_batches_lecture_split_plans_plan_id",
                        column: x => x.plan_id,
                        principalTable: "lecture_split_plans",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "lecture_batch_groups",
                columns: table => new
                {
                    batch_id = table.Column<int>(type: "integer", nullable: false),
                    group_id = table.Column<int>(type: "integer", nullable: false),
                    plan_id = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lecture_batch_groups", x => new { x.batch_id, x.group_id });
                    table.ForeignKey(
                        name: "fk_lecture_batch_groups_groups_group_id",
                        column: x => x.group_id,
                        principalTable: "groups",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lecture_batch_groups_lecture_batches_plan_id_batch_id",
                        columns: x => new { x.plan_id, x.batch_id },
                        principalTable: "lecture_batches",
                        principalColumns: new[] { "plan_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sessions_lecture_batch_id",
                table: "sessions",
                column: "lecture_batch_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sessions_batch_is_lecture",
                table: "sessions",
                sql: "lecture_batch_id IS NULL OR type = 'Lecture'");

            migrationBuilder.CreateIndex(
                name: "ix_lecture_batch_groups_group_id",
                table: "lecture_batch_groups",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_lecture_batch_groups_plan_id_batch_id",
                table: "lecture_batch_groups",
                columns: new[] { "plan_id", "batch_id" });

            migrationBuilder.CreateIndex(
                name: "ix_lecture_batch_groups_plan_id_group_id",
                table: "lecture_batch_groups",
                columns: new[] { "plan_id", "group_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lecture_batches_plan_id_position",
                table: "lecture_batches",
                columns: new[] { "plan_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lecture_split_plans_offering_id_program_id_level",
                table: "lecture_split_plans",
                columns: new[] { "offering_id", "program_id", "level" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_lecture_split_plans_program_id",
                table: "lecture_split_plans",
                column: "program_id");

            migrationBuilder.AddForeignKey(
                name: "fk_sessions_lecture_batches_lecture_batch_id",
                table: "sessions",
                column: "lecture_batch_id",
                principalTable: "lecture_batches",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_sessions_lecture_batches_lecture_batch_id",
                table: "sessions");

            migrationBuilder.DropTable(
                name: "lecture_batch_groups");

            migrationBuilder.DropTable(
                name: "lecture_batches");

            migrationBuilder.DropTable(
                name: "lecture_split_plans");

            migrationBuilder.DropIndex(
                name: "ix_sessions_lecture_batch_id",
                table: "sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sessions_batch_is_lecture",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "lecture_batch_id",
                table: "sessions");
        }
    }
}
