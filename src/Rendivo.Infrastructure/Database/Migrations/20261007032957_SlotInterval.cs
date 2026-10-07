using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rendivo.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class SlotInterval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Existing tenants get the default slot interval of § 4; 0 isn't an allowed value.
            migrationBuilder.AddColumn<int>(
                name: "SlotIntervalMinutes",
                table: "Tenants",
                type: "int",
                nullable: false,
                defaultValue: 15);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SlotIntervalMinutes",
                table: "Tenants");
        }
    }
}
