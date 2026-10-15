using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Banking.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDemoSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "demo_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    checking_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    savings_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    client_address_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    write_attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_demo_sessions", x => x.id);
                    table.CheckConstraint("ck_demo_sessions_write_attempts", "write_attempts BETWEEN 0 AND 20");
                    table.ForeignKey(
                        name: "FK_demo_sessions_users_id",
                        column: x => x.id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_demo_sessions_client_address_hash_created_at",
                table: "demo_sessions",
                columns: new[] { "client_address_hash", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_demo_sessions_created_at",
                table: "demo_sessions",
                column: "created_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "demo_sessions");
        }
    }
}
