using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FakturowanieKSeF.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class HarmonogramWysylekKsef : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastAttemptAt",
                table: "KsefSubmissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NeedsAttentionSince",
                table: "KsefSubmissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "NextAttemptAt",
                table: "KsefSubmissions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_KsefSubmissions_NextAttemptAt",
                table: "KsefSubmissions",
                column: "NextAttemptAt",
                filter: "\"NextAttemptAt\" IS NOT NULL");
        
            // Wysyłki w toku i przyjęte bez UPO (z sesją aplikacji, nie starsze niż 7 dni) - do przetworzenia od razu
            migrationBuilder.Sql("""
                UPDATE "KsefSubmissions" SET "NextAttemptAt" = now() AT TIME ZONE 'UTC'
                WHERE "CompletedAt" IS NULL
                   OR ("KsefNumber" IS NOT NULL AND "UpoXml" IS NULL AND "SessionReferenceNumber" IS NOT NULL
                       AND "SentAt" > (now() AT TIME ZONE 'UTC') - interval '7 days');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_KsefSubmissions_NextAttemptAt",
                table: "KsefSubmissions");

            migrationBuilder.DropColumn(
                name: "LastAttemptAt",
                table: "KsefSubmissions");

            migrationBuilder.DropColumn(
                name: "NeedsAttentionSince",
                table: "KsefSubmissions");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "KsefSubmissions");
        }
    }
}
