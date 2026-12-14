using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EduCore.Tests.Infrastructure;

/// <summary>
/// Holds a centre's named lock (see <c>CentreLocks</c>) from outside the app, as a request in
/// flight would, until disposed.
/// </summary>
public sealed class HeldLock : IAsyncDisposable
{
    private readonly EduCoreDbContext _db;
    private readonly IDbContextTransaction _transaction;

    private HeldLock(EduCoreDbContext db, IDbContextTransaction transaction)
    {
        _db = db;
        _transaction = transaction;
    }

    public static async Task<HeldLock> TakeAsync(ApiFixture fixture, int centreId, string name, bool exclusive)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var db = fixture.CreateDbContext();
        var transaction = await db.Database.BeginTransactionAsync();
        var resource = $"educore/{name}/{centreId}";
        var mode = exclusive ? "Exclusive" : "Shared";
        var granted = await db.Database
            .SqlQuery<int>($"DECLARE @result int; EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = {mode}, @LockOwner = 'Transaction', @LockTimeout = 5000; SELECT @result AS Value")
            .ToListAsync();
        Assert.True(granted.Single() >= 0, $"Could not take {resource}: {granted.Single()}");
        return new HeldLock(db, transaction);
    }

    /// <summary>The context holding the lock; what it saves is part of the lock's transaction.</summary>
    public EduCoreDbContext Db => _db;

    /// <summary>Saves what was done under the lock and releases it.</summary>
    public Task CommitAsync() => _transaction.CommitAsync();

    public async ValueTask DisposeAsync()
    {
        if (_transaction.GetDbTransaction().Connection is not null)
        {
            await _transaction.RollbackAsync();
        }

        await _transaction.DisposeAsync();
        await _db.DisposeAsync();
    }
}
