using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FindMyParty.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class HostApplications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ReviewRequestedAt",
                table: "Parties",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartiesApproved",
                table: "AspNetUsers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Hosts who were live before reviews existed: each party that went live counts as approved (up to the two
            // that make a host trusted), so nobody who already hosts finds their next party held back.
            migrationBuilder.Sql("""
                UPDATE "AspNetUsers" AS u
                SET "PartiesApproved" = LEAST(2, live.n)
                FROM (SELECT "HostId"::text AS id, COUNT(*) AS n FROM "Parties" WHERE "Status" IN (1, 3) GROUP BY "HostId") AS live
                WHERE u."Id" = live.id;
                """);

            migrationBuilder.CreateTable(
                name: "HostApplications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    VenueName = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Latitude = table.Column<double>(type: "double precision", nullable: false),
                    Longitude = table.Column<double>(type: "double precision", nullable: false),
                    Address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CitySlug = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Role = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Instagram = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Nights = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    Capacity = table.Column<int>(type: "integer", nullable: true),
                    Note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RejectReason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    VenueId = table.Column<Guid>(type: "uuid", nullable: true),
                    ClaimedVenueId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HostApplications", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HostApplications_ClaimedVenueId",
                table: "HostApplications",
                column: "ClaimedVenueId");

            migrationBuilder.CreateIndex(
                name: "IX_HostApplications_Status_CreatedAt",
                table: "HostApplications",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_HostApplications_UserId_CreatedAt",
                table: "HostApplications",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_HostApplications_UserId_Pending",
                table: "HostApplications",
                column: "UserId",
                unique: true,
                filter: "\"Status\" = 'pending'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HostApplications");

            migrationBuilder.DropColumn(
                name: "ReviewRequestedAt",
                table: "Parties");

            migrationBuilder.DropColumn(
                name: "PartiesApproved",
                table: "AspNetUsers");
        }
    }
}
