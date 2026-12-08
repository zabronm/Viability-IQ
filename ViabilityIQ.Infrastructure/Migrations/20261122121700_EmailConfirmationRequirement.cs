using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using ViabilityIQ.Infrastructure.Data;

namespace ViabilityIQ.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261122121700_EmailConfirmationRequirement")]
public sealed class EmailConfirmationRequirement : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "EmailConfirmationRequired",
            table: "tblApplicationUsers",
            type: "bit",
            nullable: false,
            defaultValue: false);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "EmailConfirmationRequired",
            table: "tblApplicationUsers");
    }
}
