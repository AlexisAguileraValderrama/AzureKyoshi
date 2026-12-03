using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AzureKyoshi.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddModuleAndExerciseLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExerciseTitle",
                table: "StudyModules",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExerciseUrl",
                table: "StudyModules",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModuleUrl",
                table: "StudyModules",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExerciseTitle",
                table: "StudyModules");

            migrationBuilder.DropColumn(
                name: "ExerciseUrl",
                table: "StudyModules");

            migrationBuilder.DropColumn(
                name: "ModuleUrl",
                table: "StudyModules");
        }
    }
}
