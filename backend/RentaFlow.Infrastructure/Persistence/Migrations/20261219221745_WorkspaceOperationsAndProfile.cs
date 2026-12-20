using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentaFlow.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkspaceOperationsAndProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RentCharges_ContractId_BillingPeriod",
                table: "RentCharges");

            migrationBuilder.AddColumn<string>(
                name: "AvatarFileKey",
                table: "Users",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Users",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<Guid>(
                name: "SecurityStamp",
                table: "Users",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<string>(
                name: "Concept",
                table: "RentCharges",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "Renta mensual");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "RentCharges",
                type: "nvarchar(400)",
                maxLength: 400,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "RentCharges",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "SecurityStamp",
                table: "RefreshTokens",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<bool>(
                name: "TrackExpenses",
                table: "Organizations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "RenewedFromId",
                table: "Contracts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Expenses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PropertyId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Category = table.Column<int>(type: "int", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ExpenseDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    RecordedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Expenses", x => new { x.OrganizationId, x.Id });
                    table.ForeignKey(
                        name: "FK_Expenses_Organizations_OrganizationId",
                        column: x => x.OrganizationId,
                        principalTable: "Organizations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Expenses_Properties_OrganizationId_PropertyId",
                        columns: x => new { x.OrganizationId, x.PropertyId },
                        principalTable: "Properties",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Expenses_Users_OrganizationId_RecordedByUserId",
                        columns: x => new { x.OrganizationId, x.RecordedByUserId },
                        principalTable: "Users",
                        principalColumns: new[] { "OrganizationId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RentCharges_ContractId_BillingPeriod",
                table: "RentCharges",
                columns: new[] { "ContractId", "BillingPeriod" },
                unique: true,
                filter: "[Kind] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_Contracts_OrganizationId_RenewedFromId",
                table: "Contracts",
                columns: new[] { "OrganizationId", "RenewedFromId" },
                unique: true,
                filter: "[RenewedFromId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_OrganizationId_ExpenseDate",
                table: "Expenses",
                columns: new[] { "OrganizationId", "ExpenseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_OrganizationId_PropertyId",
                table: "Expenses",
                columns: new[] { "OrganizationId", "PropertyId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_OrganizationId_RecordedByUserId",
                table: "Expenses",
                columns: new[] { "OrganizationId", "RecordedByUserId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Contracts_Contracts_OrganizationId_RenewedFromId",
                table: "Contracts",
                columns: new[] { "OrganizationId", "RenewedFromId" },
                principalTable: "Contracts",
                principalColumns: new[] { "OrganizationId", "Id" },
                onDelete: ReferentialAction.Restrict);

            // Upgrade an existing demo once without enabling expenses for customer organizations.
            migrationBuilder.Sql("""
                EXEC(N'
                    DECLARE @demo uniqueidentifier = ''d92f079a-5fd9-4c11-8b29-b5828c391843'';
                    DECLARE @recorder uniqueidentifier = (
                        SELECT [Id] FROM [Users] WHERE [OrganizationId] = @demo AND [Email] = ''contabilidad@rentaflow.demo''
                    );
                    IF @recorder IS NOT NULL
                    BEGIN
                        DECLARE @now datetimeoffset = SYSUTCDATETIME();
                        DECLARE @today date = CONVERT(date, @now AT TIME ZONE ''Central Standard Time (Mexico)'');
                        UPDATE [Organizations] SET [TrackExpenses] = 1 WHERE [Id] = @demo;
                        INSERT INTO [Expenses] ([Id], [OrganizationId], [PropertyId], [Category], [Description], [Amount],
                            [ExpenseDate], [Reference], [RecordedByUserId], [CreatedAt])
                        SELECT NEWID(), @demo, p.[Id], x.Category, x.Description, x.Amount,
                            DATEADD(day, CASE WHEN DAY(@today) - 1 < x.OffsetDays THEN DAY(@today) - 1 ELSE x.OffsetDays END,
                                DATEFROMPARTS(YEAR(@today), MONTH(@today), 1)), x.Reference, @recorder, @now
                        FROM (VALUES
                            (N''Torre Bonadea Corporativo'', 0, N''Servicio preventivo de elevadores'', 6800.00, 0, N''MTTO-ELEV''),
                            (N''Torre Bonadea Corporativo'', 2, N''Turno nocturno de vigilancia'', 8450.00, 4, N''SEG-01''),
                            (N''Plaza Médica Lomas'', 3, N''Limpieza de áreas comunes'', 3200.00, 5, N''LIMP-01''),
                            (N''Plaza Médica Lomas'', 1, N''Alumbrado de estacionamiento'', 1850.50, 6, NULL),
                            (NULL, 4, N''Cuota administrativa'', 910.00, 8, NULL)
                        ) AS x(PropertyName, Category, Description, Amount, OffsetDays, Reference)
                        OUTER APPLY (
                            SELECT TOP (1) [Id] FROM [Properties]
                            WHERE [OrganizationId] = @demo AND [Name] = x.PropertyName ORDER BY [Id]
                        ) p;
                    END');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                EXEC(N'IF EXISTS (SELECT 1 FROM [RentCharges] WHERE [Kind] <> 0)
                    THROW 50001, ''La migración anterior no admite cargos extraordinarios.'', 1;');
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Contracts_Contracts_OrganizationId_RenewedFromId",
                table: "Contracts");

            migrationBuilder.DropTable(
                name: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_RentCharges_ContractId_BillingPeriod",
                table: "RentCharges");

            migrationBuilder.DropIndex(
                name: "IX_Contracts_OrganizationId_RenewedFromId",
                table: "Contracts");

            migrationBuilder.DropColumn(
                name: "AvatarFileKey",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SecurityStamp",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Concept",
                table: "RentCharges");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "RentCharges");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "RentCharges");

            migrationBuilder.DropColumn(
                name: "SecurityStamp",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "TrackExpenses",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "RenewedFromId",
                table: "Contracts");

            migrationBuilder.CreateIndex(
                name: "IX_RentCharges_ContractId_BillingPeriod",
                table: "RentCharges",
                columns: new[] { "ContractId", "BillingPeriod" },
                unique: true);
        }
    }
}
