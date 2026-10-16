using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CourseScheduling.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSpecializationHierarchy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "parent_specialization_id",
                table: "specializations",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_specializations_parent_specialization_id",
                table: "specializations",
                column: "parent_specialization_id");

            migrationBuilder.AddForeignKey(
                name: "fk_specializations_specializations_parent_specialization_id",
                table: "specializations",
                column: "parent_specialization_id",
                principalTable: "specializations",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_specializations_specializations_parent_specialization_id",
                table: "specializations");

            migrationBuilder.DropIndex(
                name: "ix_specializations_parent_specialization_id",
                table: "specializations");

            migrationBuilder.DropColumn(
                name: "parent_specialization_id",
                table: "specializations");
        }
    }
}
