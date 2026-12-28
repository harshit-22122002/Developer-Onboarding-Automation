using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperOnboarding.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SetupTemplates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SetupTemplates",
                columns: table => new
                {
                    SetupTemplateId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Revision = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SetupTemplates", x => x.SetupTemplateId);
                });

            migrationBuilder.CreateTable(
                name: "TemplateRequirements",
                columns: table => new
                {
                    TemplateRequirementId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SetupTemplateId = table.Column<int>(type: "int", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SoftwareKey = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    SoftwareName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RequiredVersion = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    VersionRule = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ApprovedSource = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TemplateRequirements", x => x.TemplateRequirementId);
                    table.ForeignKey(
                        name: "FK_TemplateRequirements_SetupTemplates_SetupTemplateId",
                        column: x => x.SetupTemplateId,
                        principalTable: "SetupTemplates",
                        principalColumn: "SetupTemplateId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SetupTemplates_Name",
                table: "SetupTemplates",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TemplateRequirements_SetupTemplateId_SoftwareKey",
                table: "TemplateRequirements",
                columns: new[] { "SetupTemplateId", "SoftwareKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TemplateRequirements");

            migrationBuilder.DropTable(
                name: "SetupTemplates");
        }
    }
}
