using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rendivo.Infrastructure.Database.Migrations
{
    /// <inheritdoc />
    public partial class RemindersAndExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AppointmentReminders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AppointmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    StartUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    SentAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppointmentReminders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppointmentReminders_Appointments_TenantId_AppointmentId",
                        columns: x => new { x.TenantId, x.AppointmentId },
                        principalTable: "Appointments",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppointmentReminders_TenantId_AppointmentId_StartUtc",
                table: "AppointmentReminders",
                columns: new[] { "TenantId", "AppointmentId", "StartUtc" },
                unique: true);

            // Pending bookings already past their expiry were never scheduled to expire (STS-006); expire them here.
            migrationBuilder.Sql("UPDATE Appointments SET Status = N'Expired' WHERE Status = N'Pending' AND PendingExpiresAtUtc <= SYSUTCDATETIME()");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE Appointments SET Status = N'Pending' WHERE Status = N'Expired'");

            migrationBuilder.DropTable(
                name: "AppointmentReminders");
        }
    }
}
