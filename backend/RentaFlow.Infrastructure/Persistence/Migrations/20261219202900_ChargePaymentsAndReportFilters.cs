using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentaFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ChargePaymentsAndReportFilters : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastPaymentAt",
                table: "RentCharges",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PaidAmount",
                table: "RentCharges",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "ChargePayments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RentChargeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Method = table.Column<int>(type: "int", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    PaidAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChargePayments", x => new { x.OrganizationId, x.Id });
                    table.ForeignKey(
                        name: "FK_ChargePayments_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChargePayments_RentCharges_OrganizationId_RentChargeId",
                        columns: x => new { x.OrganizationId, x.RentChargeId },
                        principalTable: "RentCharges",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChargePayments_Users_OrganizationId_RecordedByUserId",
                        columns: x => new { x.OrganizationId, x.RecordedByUserId },
                        principalTable: "Users",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            // Existing paid charges came from a transfer receipt approved by ReviewedByUserId.
            migrationBuilder.Sql(
                """
                EXEC(N'
                    IF EXISTS (
                        SELECT 1 FROM [RentCharges]
                        WHERE [Status] = 2 AND ([PaidAt] IS NULL OR [ReviewedByUserId] IS NULL)
                    )
                        THROW 51000, N''Hay cargos liquidados sin fecha o revisor. Revisa los datos antes de migrar.'', 1;

                    INSERT INTO [ChargePayments] ([Id], [OrganizationId], [RentChargeId], [Amount], [Method], [PaidAt], [RecordedByUserId])
                    SELECT NEWID(), [OrganizationId], [Id], [TotalAmount], 0,
                        SWITCHOFFSET([PaidAt], ''+00:00''), [ReviewedByUserId]
                    FROM [RentCharges]
                    WHERE [Status] = 2;

                    UPDATE [RentCharges]
                    SET [PaidAmount] = [TotalAmount], [LastPaymentAt] = SWITCHOFFSET([PaidAt], ''+00:00'')
                    WHERE [Status] = 2;
                ');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RentCharges_OrganizationId_DueDate",
                table: "RentCharges",
                columns: new[] { "OrganizationId", "DueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_RentCharges_OrganizationId_LastPaymentAt",
                table: "RentCharges",
                columns: new[] { "OrganizationId", "LastPaymentAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ChargePayments_OrganizationId_RecordedByUserId",
                table: "ChargePayments",
                columns: new[] { "OrganizationId", "RecordedByUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_ChargePayments_OrganizationId_RentChargeId_PaidAt",
                table: "ChargePayments",
                columns: new[] { "OrganizationId", "RentChargeId", "PaidAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChargePayments");

            migrationBuilder.DropIndex(
                name: "IX_RentCharges_OrganizationId_DueDate",
                table: "RentCharges");

            migrationBuilder.DropIndex(
                name: "IX_RentCharges_OrganizationId_LastPaymentAt",
                table: "RentCharges");

            migrationBuilder.DropColumn(
                name: "LastPaymentAt",
                table: "RentCharges");

            migrationBuilder.DropColumn(
                name: "PaidAmount",
                table: "RentCharges");
        }
    }
}
