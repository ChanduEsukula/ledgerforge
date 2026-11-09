using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentRiskAssessmentsTable : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payment_risk_assessments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    operation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    destination_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    description = table.Column<string>(type: "character varying(280)", maxLength: 280, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    model_name = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    model_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    feature_schema_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    risk_score = table.Column<double>(type: "double precision", nullable: true),
                    raw_log_odds = table.Column<double>(type: "double precision", nullable: true),
                    risk_category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    advisory_decision = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    elevated_threshold = table.Column<double>(type: "double precision", nullable: false),
                    review_threshold = table.Column<double>(type: "double precision", nullable: false),
                    features_json = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    feature_contributions_json = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    explanation_summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    limitations_json = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: false),
                    evaluated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_risk_assessments", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_payment_risk_assessments_operation_id",
                table: "payment_risk_assessments",
                column: "operation_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_payment_risk_assessments_owner_evaluated_at",
                table: "payment_risk_assessments",
                columns: new[] { "owner_user_id", "evaluated_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payment_risk_assessments");
        }
    }
}
