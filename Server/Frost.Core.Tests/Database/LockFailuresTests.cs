using Frost.Core.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Frost.Core.Tests.Database;

/// <summary>例外がロックの失敗かどうかの見分け（LockFailures）を、例外を組み立てて確かめる。</summary>
public class LockFailuresTests
{
    [Theory]
    [InlineData(PostgresErrorCodes.LockNotAvailable)]
    [InlineData(PostgresErrorCodes.DeadlockDetected)]
    public void ロックを待つ上限とデッドロックは_包まれていてもロックの失敗とみなす(string sqlState)
    {
        var postgres = new PostgresException("テスト", "ERROR", "ERROR", sqlState);

        Assert.True(LockFailures.IsLockFailure(postgres));
        Assert.True(LockFailures.IsLockFailure(new DbUpdateException("テスト", postgres)));
        Assert.True(LockFailures.IsLockFailure(
            new InvalidOperationException("テスト", new DbUpdateException("テスト", postgres))));
    }

    [Fact]
    public void ほかの例外は_ロックの失敗とみなさない()
    {
        var duplicated = new PostgresException("テスト", "ERROR", "ERROR", PostgresErrorCodes.UniqueViolation);

        Assert.False(LockFailures.IsLockFailure(new DbUpdateException("テスト", duplicated)));
        Assert.False(LockFailures.IsLockFailure(new DbUpdateConcurrencyException("テスト")));
        Assert.False(LockFailures.IsLockFailure(new TimeoutException("テスト")));
    }
}
