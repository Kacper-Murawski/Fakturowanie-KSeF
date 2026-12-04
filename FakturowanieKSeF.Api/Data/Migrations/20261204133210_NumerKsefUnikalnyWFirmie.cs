using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FakturowanieKSeF.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class NumerKsefUnikalnyWFirmie : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invoices_CompanyId_KsefNumber",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_KsefNumber",
                table: "Invoices");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CompanyId_KsefNumber",
                table: "Invoices",
                columns: new[] { "CompanyId", "KsefNumber" },
                unique: true,
                filter: "\"KsefNumber\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Invoices_CompanyId_KsefNumber",
                table: "Invoices");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CompanyId_KsefNumber",
                table: "Invoices",
                columns: new[] { "CompanyId", "KsefNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_KsefNumber",
                table: "Invoices",
                column: "KsefNumber",
                unique: true,
                filter: "\"KsefNumber\" IS NOT NULL");
        }
    }
}
