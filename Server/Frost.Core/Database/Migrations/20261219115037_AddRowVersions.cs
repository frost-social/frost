using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Frost.Core.Database.Migrations
{
    /// <summary>
    /// 行の版（xmin）を、すべてのテーブルで比べるようにする。
    /// xmin は PostgreSQL がどの行にも持っている列なので、AddColumn があっても、Npgsql は SQL を作らない。
    /// モデルのスナップショット（FrostDbContextModelSnapshot）を、今のモデルに合わせるためのマイグレーション。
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
