using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperOnboarding.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DispatchedVariableNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DispatchedVariableNames",
                table: "OnboardingTasks",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DispatchedVariableNames",
                table: "OnboardingTasks");
        }
    }
}
