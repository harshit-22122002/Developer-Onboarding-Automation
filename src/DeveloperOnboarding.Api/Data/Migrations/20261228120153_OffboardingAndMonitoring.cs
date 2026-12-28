using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperOnboarding.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class OffboardingAndMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ComplianceCheckedAt",
                table: "Devices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ComplianceIssues",
                table: "Devices",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<DateTime>(
                name: "LastReminderAt",
                table: "Developers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OverdueReminders",
                table: "Developers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "Offboardings",
                columns: table => new
                {
                    OffboardingId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DeveloperId = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SecretsToRotate = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    SecretsRotatedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SecretsRotatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Offboardings", x => x.OffboardingId);
                    table.ForeignKey(
                        name: "FK_Offboardings_Developers_DeveloperId",
                        column: x => x.DeveloperId,
                        principalTable: "Developers",
                        principalColumn: "DeveloperId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DeviceCleanups",
                columns: table => new
                {
                    DeviceCleanupId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OffboardingId = table.Column<int>(type: "int", nullable: false),
                    DeviceId = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Folders = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RemovedVariables = table.Column<int>(type: "int", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    FinishedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceCleanups", x => x.DeviceCleanupId);
                    table.ForeignKey(
                        name: "FK_DeviceCleanups_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "DeviceId");
                    table.ForeignKey(
                        name: "FK_DeviceCleanups_Offboardings_OffboardingId",
                        column: x => x.OffboardingId,
                        principalTable: "Offboardings",
                        principalColumn: "OffboardingId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeviceCleanups_DeviceId",
                table: "DeviceCleanups",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_DeviceCleanups_OffboardingId",
                table: "DeviceCleanups",
                column: "OffboardingId");

            migrationBuilder.CreateIndex(
                name: "IX_Offboardings_DeveloperId",
                table: "Offboardings",
                column: "DeveloperId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeviceCleanups");

            migrationBuilder.DropTable(
                name: "Offboardings");

            migrationBuilder.DropColumn(
                name: "ComplianceCheckedAt",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "ComplianceIssues",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "LastReminderAt",
                table: "Developers");

            migrationBuilder.DropColumn(
                name: "OverdueReminders",
                table: "Developers");
        }
    }
}
