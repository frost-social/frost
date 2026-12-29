using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Frost.Core.Database.Migrations
{
    /// <summary>
    /// ログインの失敗の回数と、ロックが解ける時刻を、users から login_lockouts テーブルに分ける。
    /// 行の版（xmin）を、すべてのテーブルで比べるようにする変更も入っている。
    /// xmin は PostgreSQL がどの行にも持っている列なので、AddColumn や DropColumn があっても、Npgsql は SQL を作らない。
    /// </summary>
    public partial class SplitLoginLockouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "users",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "sessions",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "email_confirmations",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.CreateTable(
                name: "login_lockouts",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    failed_count = table.Column<int>(type: "integer", nullable: false),
                    lockout_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_login_lockouts", x => x.user_id);
                    table.ForeignKey(
                        name: "fk_login_lockouts_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            // 今いるユーザーの分の行を作り、回数とロックの時刻を写してから、users の列を消す
            migrationBuilder.Sql("""
                INSERT INTO login_lockouts (user_id, failed_count, lockout_end)
                SELECT id, failed_login_count, lockout_end FROM users;
                """);

            migrationBuilder.DropColumn(
                name: "failed_login_count",
                table: "users");

            migrationBuilder.DropColumn(
                name: "lockout_end",
                table: "users");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "xmin",
                table: "users");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "email_confirmations");

            migrationBuilder.AddColumn<int>(
                name: "failed_login_count",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "lockout_end",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            // login_lockouts の回数とロックの時刻を、users の列に写し戻してから、login_lockouts を消す
            migrationBuilder.Sql("""
                UPDATE users SET failed_login_count = l.failed_count, lockout_end = l.lockout_end
                FROM login_lockouts l WHERE l.user_id = users.id;
                """);

            migrationBuilder.DropTable(
                name: "login_lockouts");
        }
    }
}
