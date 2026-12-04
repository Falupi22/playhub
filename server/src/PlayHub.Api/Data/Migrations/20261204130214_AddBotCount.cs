using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PlayHub.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBotCount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BotCount",
                table: "GameRecords",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BotCount",
                table: "GameRecords");
        }
    }
}
