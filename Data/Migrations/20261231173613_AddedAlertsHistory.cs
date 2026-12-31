using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BOT_Greg_v2_API.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddedAlertsHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AlertsGuildHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    MatchId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Type = table.Column<int>(type: "int", nullable: false),
                    GuildId = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertsGuildHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertsGuildHistory_Guilds_GuildId",
                        column: x => x.GuildId,
                        principalTable: "Guilds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "AlertsHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    MatchId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Type = table.Column<int>(type: "int", nullable: false),
                    DateTime = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertsHistory", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_AlertsGuildHistory_GuildId",
                table: "AlertsGuildHistory",
                column: "GuildId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertsGuildHistory_MatchId",
                table: "AlertsGuildHistory",
                column: "MatchId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertsHistory_MatchId_Type",
                table: "AlertsHistory",
                columns: new[] { "MatchId", "Type" },
                unique: true);

            // without the old rows the alerts of already processed matches would be sent again (Type: 0 = Match, 2 = Result)
            migrationBuilder.Sql("INSERT INTO `AlertsHistory` (`Id`, `MatchId`, `Type`, `DateTime`, `CreatedAt`, `UpdatedAt`) SELECT `Id`, `MatchId`, 0, `DateTime`, `CreatedAt`, `UpdatedAt` FROM `HistoryMatchAlerts`;");
            migrationBuilder.Sql("INSERT INTO `AlertsHistory` (`Id`, `MatchId`, `Type`, `DateTime`, `CreatedAt`, `UpdatedAt`) SELECT `Id`, `MatchId`, 2, NULL, `CreatedAt`, `UpdatedAt` FROM `HistoryResultAlerts`;");

            migrationBuilder.DropTable(
                name: "HistoryMatchAlerts");

            migrationBuilder.DropTable(
                name: "HistoryResultAlerts");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "HistoryMatchAlerts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    AlertsSent = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DateTime = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    MatchId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistoryMatchAlerts", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "HistoryResultAlerts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false, collation: "ascii_general_ci"),
                    AlertsSent = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    MatchId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistoryResultAlerts", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_HistoryMatchAlerts_MatchId",
                table: "HistoryMatchAlerts",
                column: "MatchId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_HistoryResultAlerts_MatchId",
                table: "HistoryResultAlerts",
                column: "MatchId",
                unique: true);

            // the old AlertsSent counts are gone
            migrationBuilder.Sql("INSERT INTO `HistoryMatchAlerts` (`Id`, `MatchId`, `DateTime`, `AlertsSent`, `CreatedAt`, `UpdatedAt`) SELECT `Id`, `MatchId`, `DateTime`, 0, `CreatedAt`, `UpdatedAt` FROM `AlertsHistory` WHERE `Type` = 0;");
            migrationBuilder.Sql("INSERT INTO `HistoryResultAlerts` (`Id`, `MatchId`, `AlertsSent`, `CreatedAt`, `UpdatedAt`) SELECT `Id`, `MatchId`, 0, `CreatedAt`, `UpdatedAt` FROM `AlertsHistory` WHERE `Type` = 2;");

            migrationBuilder.DropTable(
                name: "AlertsGuildHistory");

            migrationBuilder.DropTable(
                name: "AlertsHistory");
        }
    }
}
