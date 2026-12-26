using System.Data;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EduCore.Infrastructure.Common;

public sealed record CentreLockOptions(int TimeoutMilliseconds);

/// <summary>
/// Named locks per centre, held for one database transaction (SQL Server application locks).
/// A check and the save it guards run under the same lock, so nothing can change in between:
/// money writes hold <see cref="Books"/> shared while closing a month holds it exclusive; staff
/// changes hold <see cref="Staff"/> exclusive. The lock name always takes the centre from the
/// tenant context, so centres never wait on each other.
/// </summary>
public sealed class CentreLocks(EduCoreDbContext db, ITenantContext tenant, CentreLockOptions options)
{
    public const string Books = "books";
    public const string Staff = "staff";

    /// <summary>Taking the next receipt number; payments queue for it instead of racing.</summary>
    public const string Receipts = "receipts";

    /// <summary>Opening a month's reminder; two people on the same list cannot remind a family twice.</summary>
    public const string Reminders = "reminders";

    /// <summary>The platform's own accounts (see <see cref="RunPlatformAsync"/>).</summary>
    public const string PlatformAccounts = "accounts";

    /// <summary>The offline copy's key, codes and file (see <see cref="RunPlatformAsync"/>).</summary>
    public const string OfflineCopies = "offline";

    /// <summary>What the platform writes on receipts and renewal reminders (see <see cref="RunPlatformAsync"/>).</summary>
    public const string BillingSettings = "billing-settings";

    /// <summary>
    /// Runs <paramref name="work"/> in a new transaction holding the centre's lock. The tracked
    /// entities are cleared first, so the work loads what it needs. When the lock is not granted
    /// in time the work does not run and the result is a <c>busy</c> conflict on <paramref name="busyField"/>.
    /// Exceptions from the work roll the transaction back and pass on to the caller.
    /// </summary>
    public Task<Result<T>> RunAsync<T>(
        string name, bool exclusive, string busyField, Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (!tenant.IsResolved)
        {
            throw new InvalidOperationException("A centre lock needs a resolved centre.");
        }

        var resource = $"educore/{name}/{tenant.CentreId}";
        var strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await AcquireAsync(resource, exclusive, transaction, cancellationToken))
            {
                return Result<T>.Conflict(busyField, ErrorCodes.Busy);
            }

            var result = await work(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    /// <summary>
    /// <see cref="RunAsync"/> for the platform's own records (its accounts), which belong to no
    /// centre: one lock for the whole platform, taken exclusive.
    /// </summary>
    public Task<Result<T>> RunPlatformAsync<T>(
        string name, string busyField, Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        var resource = $"educore/platform/{name}";
        var strategy = db.Database.CreateExecutionStrategy();
        return strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (!await AcquireAsync(resource, exclusive: true, transaction, cancellationToken))
            {
                return Result<T>.Conflict(busyField, ErrorCodes.Busy);
            }

            var result = await work(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        });
    }

    /// <summary>
    /// Takes the centre's lock inside the transaction <see cref="RunAsync"/> already opened,
    /// until that transaction ends. False when it is not granted in time.
    /// </summary>
    public Task<bool> HoldAsync(string name, bool exclusive, CancellationToken cancellationToken = default)
    {
        var transaction = db.Database.CurrentTransaction
            ?? throw new InvalidOperationException("A held lock needs the transaction of RunAsync.");
        if (!tenant.IsResolved)
        {
            throw new InvalidOperationException("A centre lock needs a resolved centre.");
        }

        return AcquireAsync($"educore/{name}/{tenant.CentreId}", exclusive, transaction, cancellationToken);
    }

    private async Task<bool> AcquireAsync(string resource, bool exclusive, IDbContextTransaction transaction, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction.GetDbTransaction();
        command.CommandText =
            "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = @mode, @LockOwner = 'Transaction', @LockTimeout = @timeout;";
        command.Parameters.Add(new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output });
        command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
        command.Parameters.Add(new SqlParameter("@mode", SqlDbType.VarChar, 32) { Value = exclusive ? "Exclusive" : "Shared" });
        command.Parameters.Add(new SqlParameter("@timeout", SqlDbType.Int) { Value = options.TimeoutMilliseconds });
        await command.ExecuteNonQueryAsync(cancellationToken);

        // 0: granted at once; 1: granted after waiting; negative: timed out, cancelled or deadlocked.
        return command.Parameters["@result"].Value is int code && code >= 0;
    }
}
