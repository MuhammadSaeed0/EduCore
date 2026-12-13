using System.Text.RegularExpressions;
using EduCore.Domain.Centres;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Infrastructure.Platform;

public sealed record PlanView(int Id, string Code, string Name);

public sealed record CentreSummary(
    int Id, string Slug, string Name, CentreStatus Status, string PlanCode, string PlanName, string? PrimaryHostName);

public sealed record DomainView(int Id, string HostName, bool IsPrimary);

public sealed record ManagerView(int Id, string FullName, string? Email, string? Phone, bool IsActive);

public sealed record CentreDetail(
    int Id,
    string Slug,
    string Name,
    string? Phone,
    string? Address,
    string Currency,
    CentreStatus Status,
    int PlanId,
    string PlanCode,
    string PlanName,
    IReadOnlyList<DomainView> Domains,
    IReadOnlyList<ManagerView> Managers,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc);

public sealed record NewCentreInput(string? Slug, string? Name, string? Phone, string? Address, string? HostName, int? PlanId);

public sealed record CentreInput(string? Name, string? Phone, string? Address);

public sealed record CentreStatusInput(CentreStatus? Status);

public sealed record CentrePlanInput(int? PlanId);

public sealed record DomainInput(string? HostName);

public sealed record NewManagerInput(string? FullName, string? Email, string? Phone, string? Password);

/// <summary>
/// Platform administration of centres: details, plan, status, domains and first managers.
/// Centres, domains, plans and users are global tables, so no centre filter is bypassed.
/// Every change that affects how a host resolves drops the cached resolution of the centre's hosts.
/// Centres are never deleted: suspending one is the way to stop it.
/// </summary>
public sealed partial class PlatformCentreService(
    EduCoreDbContext db,
    ITenantResolver resolver,
    PlatformHosts platformHosts,
    UserAccountService accounts,
    IServiceScopeFactory scopeFactory,
    AuditLog audit)
{
    public async Task<IReadOnlyList<PlanView>> PlansAsync(CancellationToken cancellationToken = default) =>
        await db.Plans.AsNoTracking()
            .OrderBy(p => p.Id)
            .Select(p => new PlanView(p.Id, p.Code, p.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<CentreSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        await db.Centres.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new CentreSummary(
                c.Id,
                c.Slug,
                c.Name,
                c.Status,
                c.Plan!.Code,
                c.Plan.Name,
                c.Domains.Where(d => d.IsPrimary).Select(d => d.HostName).FirstOrDefault()))
            .ToListAsync(cancellationToken);

    public async Task<Result<CentreDetail>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new
            {
                c.Id,
                c.Slug,
                c.Name,
                c.Phone,
                c.Address,
                c.Currency,
                c.Status,
                c.PlanId,
                PlanCode = c.Plan!.Code,
                PlanName = c.Plan.Name,
                c.CreatedAtUtc,
                c.UpdatedAtUtc,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (centre is null)
        {
            return Result<CentreDetail>.NotFound();
        }

        var domains = await db.CentreDomains.AsNoTracking()
            .Where(d => d.CentreId == id)
            .OrderByDescending(d => d.IsPrimary).ThenBy(d => d.HostName)
            .Select(d => new DomainView(d.Id, d.HostName, d.IsPrimary))
            .ToListAsync(cancellationToken);

        var managers = await (
                from user in db.Users
                join userRole in db.UserRoles on user.Id equals userRole.UserId
                join role in db.Roles on userRole.RoleId equals role.Id
                where user.CentreId == id && role.Name == Roles.Manager
                orderby user.FullName
                select new ManagerView(user.Id, user.FullName, user.Email, user.PhoneNumber, user.IsActive))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return Result<CentreDetail>.Ok(new CentreDetail(
            centre.Id, centre.Slug, centre.Name, centre.Phone, centre.Address, centre.Currency, centre.Status,
            centre.PlanId, centre.PlanCode, centre.PlanName, domains, managers, centre.CreatedAtUtc, centre.UpdatedAtUtc));
    }

    /// <summary>
    /// Creates a centre with its first (primary) domain and plan, then gives it the default grades
    /// and subjects. The slug is fixed from then on.
    /// </summary>
    public Task<bool> ExistsAsync(int id, CancellationToken cancellationToken = default) =>
        db.Centres.AnyAsync(c => c.Id == id, cancellationToken);

    public async Task<Result<CentreDetail>> CreateAsync(NewCentreInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var slug = Slug(input.Slug, errors);
        var name = Input.RequiredText(input.Name, Centre.NameMaxLength, "name", errors);
        var phone = Input.OptionalPhone(input.Phone, "phone", errors);
        var address = Input.OptionalText(input.Address, Centre.AddressMaxLength, "address", errors);
        var host = HostName(input.HostName, "hostName", errors);
        var planId = input.PlanId ?? Plan.BasicId;
        if (!await db.Plans.AnyAsync(p => p.Id == planId, cancellationToken))
        {
            errors.Add("planId", ErrorCodes.NotFound);
        }

        if (errors.Any)
        {
            return Result<CentreDetail>.Invalid(errors);
        }

        if (await db.Centres.AnyAsync(c => c.Slug == slug, cancellationToken))
        {
            return Result<CentreDetail>.Conflict("slug", ErrorCodes.Duplicate);
        }

        if (await db.CentreDomains.AnyAsync(d => d.HostName == host, cancellationToken))
        {
            return Result<CentreDetail>.Conflict("hostName", ErrorCodes.Duplicate);
        }

        var centre = new Centre
        {
            Slug = slug,
            Name = name,
            Phone = phone,
            Address = address,
            PlanId = planId,
            Domains = [new CentreDomain { HostName = host, IsPrimary = true }],
        };
        db.Centres.Add(centre);
        audit.RecordFor(centre, AuditActions.CentreCreated, "centre", slug, new { Name = name, HostName = host, PlanId = planId });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            // Someone registered the same slug or host in the meantime.
            db.ChangeTracker.Clear();
            var field = await db.Centres.AnyAsync(c => c.Slug == slug, cancellationToken) ? "slug" : "hostName";
            return Result<CentreDetail>.Conflict(field, ErrorCodes.Duplicate);
        }

        await ProvisionAsync(centre, host, cancellationToken);
        resolver.Invalidate(host);
        return await GetAsync(centre.Id, cancellationToken);
    }

    public async Task<Result<CentreDetail>> UpdateAsync(int id, CentreInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var name = Input.RequiredText(input.Name, Centre.NameMaxLength, "name", errors);
        var phone = Input.OptionalPhone(input.Phone, "phone", errors);
        var address = Input.OptionalText(input.Address, Centre.AddressMaxLength, "address", errors);
        if (errors.Any)
        {
            return Result<CentreDetail>.Invalid(errors);
        }

        return await ChangeAsync(id, AuditActions.CentreUpdated, new { Name = name, Phone = phone, Address = address }, centre =>
        {
            centre.Name = name;
            centre.Phone = phone;
            centre.Address = address;
        }, cancellationToken);
    }

    /// <summary>Suspends or reactivates a centre. Takes effect on the next request to any of its hosts.</summary>
    public Task<Result<CentreDetail>> SetStatusAsync(int id, CentreStatusInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Status is not { } status || !Enum.IsDefined(status))
        {
            return Task.FromResult(Result<CentreDetail>.Invalid("status", ErrorCodes.OutOfRange));
        }

        return ChangeAsync(id, AuditActions.CentreStatusSet, new { Status = status.ToString() }, centre =>
        {
            centre.Status = status;
        }, cancellationToken);
    }

    /// <summary>
    /// Moves a centre to another plan. The centre's own feature choices are kept: features outside
    /// the new plan simply stop being effective, and come back if the plan allows them again.
    /// </summary>
    public async Task<Result<CentreDetail>> SetPlanAsync(int id, CentrePlanInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var plan = input.PlanId is { } planId
            ? await db.Plans.Where(p => p.Id == planId).Select(p => new { p.Id, p.Code }).FirstOrDefaultAsync(cancellationToken)
            : null;
        if (plan is null)
        {
            return Result<CentreDetail>.Invalid("planId", ErrorCodes.NotFound);
        }

        return await ChangeAsync(id, AuditActions.CentrePlanSet, new { Plan = plan.Code }, centre =>
        {
            centre.PlanId = plan.Id;
        }, cancellationToken);
    }

    public async Task<Result<CentreDetail>> AddDomainAsync(int id, DomainInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var host = HostName(input.HostName, "hostName", errors);
        if (errors.Any)
        {
            return Result<CentreDetail>.Invalid(errors);
        }

        if (!await db.Centres.AnyAsync(c => c.Id == id, cancellationToken))
        {
            return Result<CentreDetail>.NotFound();
        }

        if (await db.CentreDomains.AnyAsync(d => d.HostName == host, cancellationToken))
        {
            return Result<CentreDetail>.Conflict("hostName", ErrorCodes.Duplicate);
        }

        var hasPrimary = await db.CentreDomains.AnyAsync(d => d.CentreId == id && d.IsPrimary, cancellationToken);
        db.CentreDomains.Add(new CentreDomain { CentreId = id, HostName = host, IsPrimary = !hasPrimary });
        audit.RecordFor(id, AuditActions.DomainAdded, "domain", host);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            db.ChangeTracker.Clear();
            return Result<CentreDetail>.Conflict("hostName", ErrorCodes.Duplicate);
        }

        // The host may be cached as unknown; the centre's other hosts may cache the primary host.
        await InvalidateHostsAsync(id, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Removes a domain. The primary domain cannot be removed; make another one primary first.</summary>
    public async Task<Result<CentreDetail>> RemoveDomainAsync(int id, int domainId, CancellationToken cancellationToken = default)
    {
        var domain = await db.CentreDomains.FirstOrDefaultAsync(d => d.Id == domainId && d.CentreId == id, cancellationToken);
        if (domain is null)
        {
            return Result<CentreDetail>.NotFound();
        }

        if (domain.IsPrimary)
        {
            return Result<CentreDetail>.Conflict("domain", ErrorCodes.IsPrimary);
        }

        db.CentreDomains.Remove(domain);
        audit.RecordFor(id, AuditActions.DomainRemoved, "domain", domain.HostName);
        await db.SaveChangesAsync(cancellationToken);
        resolver.Invalidate(domain.HostName);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Makes a domain the centre's primary one, in one transaction (at most one primary per centre).</summary>
    public async Task<Result<CentreDetail>> SetPrimaryDomainAsync(int id, int domainId, CancellationToken cancellationToken = default)
    {
        if (!await db.CentreDomains.AnyAsync(d => d.Id == domainId && d.CentreId == id, cancellationToken))
        {
            return Result<CentreDetail>.NotFound();
        }

        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var domains = await db.CentreDomains.Where(d => d.CentreId == id).ToListAsync(cancellationToken);
            foreach (var other in domains.Where(d => d.IsPrimary && d.Id != domainId))
            {
                other.IsPrimary = false;
            }

            // The old primary must be cleared before the new one is set, or the unique index trips.
            await db.SaveChangesAsync(cancellationToken);
            var primary = domains.Single(d => d.Id == domainId);
            primary.IsPrimary = true;
            audit.RecordFor(id, AuditActions.DomainPrimarySet, "domain", primary.HostName);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

        await InvalidateHostsAsync(id, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Creates a manager account in the centre, with a temporary password chosen by the platform admin.</summary>
    public async Task<Result<ManagerView>> AddManagerAsync(int id, NewManagerInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (!await db.Centres.AnyAsync(c => c.Id == id, cancellationToken))
        {
            return Result<ManagerView>.NotFound();
        }

        var errors = new ValidationErrors();
        var fullName = Input.RequiredText(input.FullName, ApplicationUser.FullNameMaxLength, "fullName", errors);
        if (string.IsNullOrEmpty(input.Password))
        {
            errors.Add("password", ErrorCodes.Required);
        }

        if (errors.Any)
        {
            return Result<ManagerView>.Invalid(errors);
        }

        var result = await accounts.CreateCentreUserAsync(
            id, new NewUser(fullName, input.Email, input.Phone, input.Password!, Roles.Manager), cancellationToken);
        if (!result.Succeeded)
        {
            // Several password rules can fail at once; report each field and code once.
            foreach (var (field, code) in result.Errors.Select(AccountError).Distinct())
            {
                errors.Add(field, code);
            }

            return Result<ManagerView>.Invalid(errors);
        }

        var user = result.User!;
        audit.RecordFor(id, AuditActions.ManagerAdded, "user", user.Id, new { user.FullName });
        await db.SaveChangesAsync(cancellationToken);
        return Result<ManagerView>.Ok(new ManagerView(user.Id, user.FullName, user.Email, user.PhoneNumber, user.IsActive));
    }

    private async Task<Result<CentreDetail>> ChangeAsync(
        int id, string action, object details, Action<Centre> change, CancellationToken cancellationToken)
    {
        var centre = await db.Centres.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (centre is null)
        {
            return Result<CentreDetail>.NotFound();
        }

        change(centre);
        audit.RecordFor(id, action, "centre", centre.Slug, details);

        await db.SaveChangesAsync(cancellationToken);
        await InvalidateHostsAsync(id, cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    private async Task InvalidateHostsAsync(int centreId, CancellationToken cancellationToken)
    {
        var hosts = await db.CentreDomains.AsNoTracking()
            .Where(d => d.CentreId == centreId)
            .Select(d => d.HostName)
            .ToListAsync(cancellationToken);
        foreach (var host in hosts)
        {
            resolver.Invalidate(host);
        }
    }

    /// <summary>
    /// Runs centre-scoped work (tenant-filtered services such as branding) for one centre, in a
    /// fresh scope bound to it, as if the request had come to the centre's own domain. NotFound
    /// for an unknown centre.
    /// </summary>
    public async Task<Result<T>> InCentreAsync<T>(int id, Func<IServiceProvider, Task<Result<T>>> work, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(work);
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new
            {
                c.Id,
                c.Slug,
                c.Name,
                c.Currency,
                c.Status,
                Host = c.Domains.Where(d => d.IsPrimary).Select(d => d.HostName).FirstOrDefault(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (centre is null)
        {
            return Result<T>.NotFound();
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(
            new TenantInfo(centre.Id, centre.Slug, centre.Name, centre.Currency, centre.Status, centre.Host ?? centre.Slug, centre.Host));
        return await work(scope.ServiceProvider);
    }

    /// <summary>Adds the default grades and subjects, through a context bound to the new centre.</summary>
    private async Task ProvisionAsync(Centre centre, string host, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(
            new TenantInfo(centre.Id, centre.Slug, centre.Name, centre.Currency, centre.Status, host, host));
        var centreDb = scope.ServiceProvider.GetRequiredService<EduCoreDbContext>();
        await CentreCatalogDefaults.ProvisionAsync(centreDb, cancellationToken);
    }

    private static string Slug(string? value, ValidationErrors errors)
    {
        var slug = (value ?? "").Trim().ToLowerInvariant();
        if (slug.Length == 0)
        {
            errors.Add("slug", ErrorCodes.Required);
        }
        else if (slug.Length > Centre.SlugMaxLength)
        {
            errors.Add("slug", ErrorCodes.TooLong);
        }
        else if (!SlugPattern().IsMatch(slug))
        {
            errors.Add("slug", ErrorCodes.InvalidSlug);
        }

        return slug;
    }

    private string HostName(string? value, string field, ValidationErrors errors)
    {
        var host = CentreDomain.Normalize(value ?? "");
        if (host.Length == 0)
        {
            errors.Add(field, ErrorCodes.Required);
        }
        else if (host.Length > CentreDomain.HostNameMaxLength || !HostPattern().IsMatch(host))
        {
            errors.Add(field, ErrorCodes.InvalidHost);
        }
        else if (platformHosts.Contains(host))
        {
            errors.Add(field, ErrorCodes.Reserved);
        }

        return host;
    }

    private static (string Field, string Code) AccountError(string code) => code switch
    {
        "invalid_full_name" => ("fullName", ErrorCodes.Required),
        "email_or_phone_required" => ("email", ErrorCodes.Required),
        "invalid_email" => ("email", ErrorCodes.InvalidEmail),
        "duplicate_email" => ("email", ErrorCodes.Duplicate),
        "invalid_phone" => ("phone", ErrorCodes.InvalidPhone),
        "duplicate_phone" => ("phone", ErrorCodes.Duplicate),
        _ when code.StartsWith("Password", StringComparison.Ordinal) => ("password", ErrorCodes.WeakPassword),
        _ => ("form", code),
    };

    /// <summary>Lower-case letters, digits and inner hyphens.</summary>
    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();

    /// <summary>Two or more DNS labels: letters, digits and inner hyphens, 63 characters each at most.</summary>
    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex HostPattern();
}
