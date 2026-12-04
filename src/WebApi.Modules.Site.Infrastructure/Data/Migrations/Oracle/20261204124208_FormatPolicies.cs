using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Site.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class FormatPolicies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "site_format_policies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Consent = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    Exploration = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Allowed = table.Column<string>(type: "NVARCHAR2(1400)", maxLength: 1400, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_site_format_policies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_site_format_policies_TenantId",
                table: "site_format_policies",
                column: "TenantId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "site_format_policies");
        }
    }
}
