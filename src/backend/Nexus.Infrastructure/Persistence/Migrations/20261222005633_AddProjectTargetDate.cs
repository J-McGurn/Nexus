using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nexus.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectTargetDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "TargetDate",
                table: "Projects",
                type: "date",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Projects_TargetDate",
                table: "Projects",
                sql: "\"TargetDate\" IS NULL OR \"TargetDate\" BETWEEN DATE '2000-01-01' AND DATE '2100-12-31'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Projects_TargetDate",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "TargetDate",
                table: "Projects");
        }
    }
}
