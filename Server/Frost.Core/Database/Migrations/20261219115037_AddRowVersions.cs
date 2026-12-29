using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Frost.Core.Database.Migrations
{
    /// <summary>
    /// 何も変えないマイグレーション。
    /// 行の版（xmin）を、すべてのテーブルで比べるようにする変更は、1 つ前の SplitLoginLockouts に入っている。
    /// </summary>
    public partial class AddRowVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {

        }
    }
}
