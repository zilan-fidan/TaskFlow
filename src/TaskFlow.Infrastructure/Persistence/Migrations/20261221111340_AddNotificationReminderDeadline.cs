using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNotificationReminderDeadline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReminderDueAtUtc",
                table: "Notifications",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Notifications_DeadlineReminder",
                table: "Notifications",
                columns: new[] { "UserId", "WorkItemId", "Type", "ReminderDueAtUtc" },
                unique: true,
                filter: "\"WorkItemId\" IS NOT NULL AND \"ReminderDueAtUtc\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Notifications_DeadlineReminder",
                table: "Notifications");

            migrationBuilder.DropColumn(
                name: "ReminderDueAtUtc",
                table: "Notifications");
        }
    }
}
