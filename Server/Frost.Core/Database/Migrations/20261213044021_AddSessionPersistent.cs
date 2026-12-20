using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Frost.Core.Database.Migrations
{
    /// <inheritdoc />
    public partial class AddSessionPersistent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "persistent",
                table: "sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "persistent",
                table: "sessions");
        }
    }
}
