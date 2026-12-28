using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperOnboarding.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class EdgeCaseHandling : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FailedLoginCount",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "LockedUntil",
                table: "Users",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SessionVersion",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "SoftwareRequirements",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "Repositories",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "WorkingFolder",
                table: "Repositories",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "FolderName",
                table: "Projects",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "Projects",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsPrerequisite",
                table: "OnboardingTasks",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "OverwriteLocalValues",
                table: "OnboardingTasks",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RemoveManagedVariables",
                table: "OnboardingTasks",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "RepositoryFolder",
                table: "OnboardingTasks",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "StatusNote",
                table: "OnboardingTasks",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkingFolder",
                table: "OnboardingTasks",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "EnvironmentVariables",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Revision",
                table: "Developers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "OutdatedReason",
                table: "AIPlans",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailedLoginCount",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "LockedUntil",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SessionVersion",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "SoftwareRequirements");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "Repositories");

            migrationBuilder.DropColumn(
                name: "WorkingFolder",
                table: "Repositories");

            migrationBuilder.DropColumn(
                name: "FolderName",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "IsPrerequisite",
                table: "OnboardingTasks");

            migrationBuilder.DropColumn(
                name: "OverwriteLocalValues",
                table: "OnboardingTasks");

            migrationBuilder.DropColumn(
                name: "RemoveManagedVariables",
                table: "OnboardingTasks");

            migrationBuilder.DropColumn(
                name: "RepositoryFolder",
                table: "OnboardingTasks");

            migrationBuilder.DropColumn(
                name: "StatusNote",
                table: "OnboardingTasks");

            migrationBuilder.DropColumn(
                name: "WorkingFolder",
                table: "OnboardingTasks");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "EnvironmentVariables");

            migrationBuilder.DropColumn(
                name: "Revision",
                table: "Developers");

            migrationBuilder.DropColumn(
                name: "OutdatedReason",
                table: "AIPlans");
        }
    }
}
