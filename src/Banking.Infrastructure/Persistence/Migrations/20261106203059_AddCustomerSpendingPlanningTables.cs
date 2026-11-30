using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerSpendingPlanningTables : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "monthly_category_budgets",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    year_month = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    budget_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_monthly_category_budgets", x => x.id);
                    table.CheckConstraint("ck_monthly_category_budgets_positive_amount", "budget_amount_minor_units > 0");
                });

            migrationBuilder.CreateTable(
                name: "transaction_category_assignments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_transaction_category_assignments", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_monthly_category_budgets_owner_month_category",
                table: "monthly_category_budgets",
                columns: new[] { "owner_user_id", "year_month", "category" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_transaction_category_assignments_owner_operation",
                table: "transaction_category_assignments",
                columns: new[] { "owner_user_id", "operation_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "monthly_category_budgets");

            migrationBuilder.DropTable(
                name: "transaction_category_assignments");
        }
    }
}
