using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Moba.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class MatchObjectives : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "objectives",
                table: "matches",
                type: "jsonb",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "objectives",
                table: "matches");
        }
    }
}
