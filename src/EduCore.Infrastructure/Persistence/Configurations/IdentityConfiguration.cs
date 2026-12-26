using EduCore.Domain.Academics;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.ToTable("Users", t =>
            t.HasCheckConstraint("CK_Users_EmailOrPhone", "[Email] IS NOT NULL OR [PhoneNumber] IS NOT NULL"));

        builder.Property(u => u.FullName).HasMaxLength(ApplicationUser.FullNameMaxLength).IsRequired();
        builder.Property(u => u.PhoneNumber).HasMaxLength(20).IsUnicode(false);
        builder.Property(u => u.CreatedAtUtc).HasColumnType("datetime2(0)");

        // The database's own default, so accounts that exist already keep their password.
        builder.Property(u => u.MustChangePassword).HasDefaultValue(false);

        builder.HasOne(u => u.Centre)
            .WithMany()
            .HasForeignKey(u => u.CentreId)
            .OnDelete(DeleteBehavior.Restrict);

        // Sign-in identifiers are unique within a centre (and among platform admins, CentreId NULL),
        // but the same phone or e-mail may be used at two different centres.
        builder.HasIndex(u => new { u.CentreId, u.NormalizedEmail }, "IX_Users_CentreId_NormalizedEmail")
            .IsUnique()
            .HasFilter("[NormalizedEmail] IS NOT NULL");

        builder.HasIndex(u => new { u.CentreId, u.PhoneNumber }, "IX_Users_CentreId_PhoneNumber")
            .IsUnique()
            .HasFilter("[PhoneNumber] IS NOT NULL");

        // A teacher's account: the teacher must belong to the account's own centre, and has one account at most.
        builder.HasOne<Teacher>().WithMany()
            .HasForeignKey(u => new { u.CentreId, u.TeacherId })
            .HasPrincipalKey(t => new { t.CentreId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(u => new { u.CentreId, u.TeacherId }, "IX_Users_CentreId_TeacherId")
            .IsUnique()
            .HasFilter("[TeacherId] IS NOT NULL");

        // One owner per centre.
        builder.Property(u => u.ManagerLevel).HasDefaultValue(ManagerLevel.Manager);
        builder.HasIndex(u => u.CentreId, "IX_Users_CentreId_Owner")
            .IsUnique()
            .HasFilter("[ManagerLevel] = 2");

        // An employee's job title belongs to the employee's own centre.
        builder.HasOne<StaffTitle>().WithMany()
            .HasForeignKey(u => new { u.CentreId, u.TitleId })
            .HasPrincipalKey(t => new { t.CentreId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class StaffTitleConfiguration : IEntityTypeConfiguration<StaffTitle>
{
    public void Configure(EntityTypeBuilder<StaffTitle> builder)
    {
        builder.ConfigureTenantTable("StaffTitles");
        builder.Property(t => t.Name).HasMaxLength(StaffTitle.NameMaxLength).IsRequired();
        builder.Property(t => t.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.HasIndex(t => new { t.CentreId, t.Name }).IsUnique();
    }
}

internal sealed class RoleConfiguration : IEntityTypeConfiguration<IdentityRole<int>>
{
    public void Configure(EntityTypeBuilder<IdentityRole<int>> builder)
    {
        builder.ToTable("Roles");
        builder.HasData(Roles.Seed.Select(r => new IdentityRole<int>
        {
            Id = r.Id,
            Name = r.Name,
            NormalizedName = r.Name.ToUpperInvariant(),
            ConcurrencyStamp = $"educore-role-{r.Id}",
        }));
    }
}

internal sealed class IdentityTablesConfiguration :
    IEntityTypeConfiguration<IdentityUserRole<int>>,
    IEntityTypeConfiguration<IdentityUserClaim<int>>,
    IEntityTypeConfiguration<IdentityUserLogin<int>>,
    IEntityTypeConfiguration<IdentityUserToken<int>>,
    IEntityTypeConfiguration<IdentityRoleClaim<int>>,
    IEntityTypeConfiguration<DataProtectionKey>
{
    public void Configure(EntityTypeBuilder<IdentityUserRole<int>> builder) => builder.ToTable("UserRoles");

    public void Configure(EntityTypeBuilder<IdentityUserClaim<int>> builder) => builder.ToTable("UserClaims");

    public void Configure(EntityTypeBuilder<IdentityUserLogin<int>> builder) => builder.ToTable("UserLogins");

    public void Configure(EntityTypeBuilder<IdentityUserToken<int>> builder) => builder.ToTable("UserTokens");

    public void Configure(EntityTypeBuilder<IdentityRoleClaim<int>> builder) => builder.ToTable("RoleClaims");

    public void Configure(EntityTypeBuilder<DataProtectionKey> builder) => builder.ToTable("DataProtectionKeys");
}
