using EduCore.Infrastructure.Limits;
using EduCore.Domain.Expenses;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Expenses;

public sealed record ExpenseInput(ExpenseCategory Category, int AmountPiasters, DateOnly? SpentOn, string? Description);

public sealed record ExpenseView(
    int Id,
    int Number,
    ExpenseCategory Category,
    int AmountPiasters,
    DateOnly SpentOn,
    string Description,
    string RecordedByName,
    DateTime CreatedAtUtc,
    bool IsVoided,
    DateTime? VoidedAtUtc,
    string? VoidedByName,
    string? VoidReason);

public sealed record ExpenseQuery(
    DateOnly? From = null,
    DateOnly? To = null,
    ExpenseCategory? Category = null,
    bool IncludeVoided = true,
    int Page = 1,
    int PageSize = ExpenseQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

/// <summary>A page of expenses, with the total of the ones that count (not voided) over the whole filter.</summary>
public sealed record ExpensePage(IReadOnlyList<ExpenseView> Items, int Total, int Page, int PageSize, int AmountPiasters);

public sealed record ExpenseCategoryLine(ExpenseCategory Category, int Count, int AmountPiasters);

/// <summary>
/// Money in and out in one month, by date: payments (not voided) dated in the month, minus
/// refunds, expenses and teacher payouts (not voided) dated in the month. Not the same as the monthly
/// report's "collected", which is about the month's charges whenever paid.
/// </summary>
public sealed record ProfitReport(
    DateOnly Month,
    int CashReceivedPiasters,
    int RefundedPiasters,
    int ExpensesPiasters,
    int TeacherPayoutsPiasters,
    int NetPiasters,
    IReadOnlyList<ExpenseCategoryLine> Categories);

/// <summary>Expenses (managers only) and the month's profit. Each change is one SaveChanges, audited in it.</summary>
public sealed class ExpenseService(EduCoreDbContext db, CentreClock clock, AuditLog audit, BooksService books, LimitService limits)
{
    private const int Attempts = 3;

    public Task<ExpensePage> ListAsync(ExpenseQuery query, CancellationToken cancellationToken = default) =>
        ListAsync(query, ExpenseQuery.MaxPageSize, cancellationToken);

    /// <summary>The list's query with every matching row on one page (up to the export cap; Total tells if more matched).</summary>
    public Task<ExpensePage> ListAllAsync(ExpenseQuery query, CancellationToken cancellationToken = default) =>
        ListAsync(query with { Page = 1, PageSize = ExportLimits.MaxRows }, ExportLimits.MaxRows, cancellationToken);

    private async Task<ExpensePage> ListAsync(ExpenseQuery query, int maxPageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Clamp(query.Page, 1, StudentQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, maxPageSize);

        var expenses = db.Expenses.AsNoTracking();
        if (query.From is { } from)
        {
            expenses = expenses.Where(e => e.SpentOn >= from);
        }

        if (query.To is { } to)
        {
            expenses = expenses.Where(e => e.SpentOn <= to);
        }

        if (query.Category is { } category)
        {
            expenses = expenses.Where(e => e.Category == category);
        }

        var amount = await expenses.Where(e => e.VoidedAtUtc == null).SumAsync(e => (int?)e.AmountPiasters, cancellationToken) ?? 0;
        if (!query.IncludeVoided)
        {
            expenses = expenses.Where(e => e.VoidedAtUtc == null);
        }

        var total = await expenses.CountAsync(cancellationToken);
        var items = await expenses
            .OrderByDescending(e => e.SpentOn).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(View)
            .ToListAsync(cancellationToken);
        return new ExpensePage(items, total, page, pageSize, amount);
    }

    public async Task<Result<ExpenseView>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var expense = await db.Expenses.AsNoTracking().Where(e => e.Id == id).Select(View).FirstOrDefaultAsync(cancellationToken);
        return expense is null ? Result<ExpenseView>.NotFound() : Result<ExpenseView>.Ok(expense);
    }

    public async Task<Result<ExpenseView>> CreateAsync(ExpenseInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("id", ct => CreateLockedAsync(input, actor, ct), cancellationToken);
            }
            catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
            {
                // Another expense took the number at the same moment; take the next one.
                db.ChangeTracker.Clear();
                if (attempt == Attempts)
                {
                    return Result<ExpenseView>.Conflict("id", ErrorCodes.Busy);
                }
            }
        }
    }

    private async Task<Result<ExpenseView>> CreateLockedAsync(ExpenseInput input, Actor actor, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        if (!Enum.IsDefined(input.Category))
        {
            errors.Add("category", ErrorCodes.OutOfRange);
        }

        if (input.AmountPiasters is <= 0 or > Expense.MaxAmountPiasters)
        {
            errors.Add("amountPiasters", ErrorCodes.OutOfRange);
        }

        var spentOn = input.SpentOn ?? clock.Today;
        if (spentOn > clock.Today)
        {
            errors.Add("spentOn", ErrorCodes.InFuture);
        }
        else if (spentOn < Months.Earliest)
        {
            errors.Add("spentOn", ErrorCodes.OutOfRange);
        }
        else if (await books.IsClosedAsync(spentOn, cancellationToken))
        {
            errors.Add("spentOn", ErrorCodes.MonthClosed);
        }

        var description = Input.RequiredText(input.Description, Expense.DescriptionMaxLength, "description", errors);
        if (errors.Any)
        {
            return Result<ExpenseView>.Invalid(errors);
        }

        if (await limits.RefusalAsync(LimitKeys.Expenses, 1, cancellationToken) is { } refusal)
        {
            return Result<ExpenseView>.LimitReached(refusal);
        }

        var last = await db.Expenses.MaxAsync(e => (int?)e.Number, cancellationToken) ?? 0;
        var expense = new Expense
        {
            Number = last + 1,
            Category = input.Category,
            AmountPiasters = input.AmountPiasters,
            SpentOn = spentOn,
            Description = description,
            RecordedByUserId = actor.UserId,
            RecordedByName = Truncate(actor.Name),
        };
        db.Expenses.Add(expense);
        audit.Record(AuditActions.ExpenseCreated, "expense", expense.Number,
            new { Category = (int)expense.Category, expense.AmountPiasters, expense.SpentOn, expense.Description });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await GetAsync(expense.Id, cancellationToken);
    }

    /// <summary>Cancels an expense. It stays in the history and stops counting.</summary>
    public async Task<Result<ExpenseView>> VoidAsync(int id, VoidInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        return await books.WriteAsync("id", ct => VoidLockedAsync(id, input, actor, ct), cancellationToken);
    }

    private async Task<Result<ExpenseView>> VoidLockedAsync(int id, VoidInput input, Actor actor, CancellationToken cancellationToken)
    {
        var expense = await db.Expenses.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (expense is null)
        {
            return Result<ExpenseView>.NotFound();
        }

        var errors = new ValidationErrors();
        var reason = Input.RequiredText(input.Reason, Expense.VoidReasonMaxLength, "reason", errors);
        if (errors.Any)
        {
            return Result<ExpenseView>.Invalid(errors);
        }

        if (expense.IsVoided)
        {
            return Result<ExpenseView>.Conflict("id", ErrorCodes.AlreadyVoided);
        }

        if (await books.IsClosedAsync(expense.SpentOn, cancellationToken))
        {
            return Result<ExpenseView>.Conflict("id", ErrorCodes.MonthClosed);
        }

        expense.VoidedAtUtc = DateTime.UtcNow;
        expense.VoidedByUserId = actor.UserId;
        expense.VoidedByName = Truncate(actor.Name);
        expense.VoidReason = reason;
        audit.Record(AuditActions.ExpenseVoided, "expense", expense.Number,
            new { Category = (int)expense.Category, expense.AmountPiasters, Reason = reason });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await GetAsync(id, cancellationToken);
    }

    public async Task<Result<ProfitReport>> ProfitAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        if (!Months.IsMonthStart(month) || month < Months.Earliest)
        {
            return Result<ProfitReport>.Invalid("month", ErrorCodes.OutOfRange);
        }

        var next = month.AddMonths(1);
        var cash = await db.Payments.AsNoTracking()
            .Where(p => p.PaidOn >= month && p.PaidOn < next && p.VoidedAtUtc == null)
            .SumAsync(p => (int?)p.AmountPiasters, cancellationToken) ?? 0;
        var refunded = await db.Refunds.AsNoTracking()
            .Where(r => r.RefundedOn >= month && r.RefundedOn < next)
            .SumAsync(r => (int?)r.AmountPiasters, cancellationToken) ?? 0;
        var categories = await db.Expenses.AsNoTracking()
            .Where(e => e.SpentOn >= month && e.SpentOn < next && e.VoidedAtUtc == null)
            .GroupBy(e => e.Category)
            .Select(g => new ExpenseCategoryLine(g.Key, g.Count(), g.Sum(e => e.AmountPiasters)))
            .ToListAsync(cancellationToken);
        categories = [.. categories.OrderByDescending(c => c.AmountPiasters).ThenBy(c => c.Category)];

        var payouts = await db.TeacherPayouts.AsNoTracking()
            .Where(p => p.PaidOn >= month && p.PaidOn < next && p.VoidedAtUtc == null)
            .SumAsync(p => (int?)p.AmountPiasters, cancellationToken) ?? 0;

        var spent = categories.Sum(c => c.AmountPiasters);
        return Result<ProfitReport>.Ok(new ProfitReport(month, cash, refunded, spent, payouts, cash - refunded - spent - payouts, categories));
    }

    private static readonly System.Linq.Expressions.Expression<Func<Expense, ExpenseView>> View = e => new ExpenseView(
        e.Id, e.Number, e.Category, e.AmountPiasters, e.SpentOn, e.Description, e.RecordedByName, e.CreatedAtUtc,
        e.VoidedAtUtc != null, e.VoidedAtUtc, e.VoidedByName, e.VoidReason);

    private static string Truncate(string name) =>
        name.Length <= Expense.UserNameMaxLength ? name : name[..Expense.UserNameMaxLength];
}
