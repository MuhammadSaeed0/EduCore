using EduCore.Domain.OfflineCopies;
using EduCore.Infrastructure.OfflineCopies;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class OfflineSigningKeyConfiguration : IEntityTypeConfiguration<OfflineSigningKey>
{
    public void Configure(EntityTypeBuilder<OfflineSigningKey> builder)
    {
        builder.ToTable("OfflineSigningKeys", t => t.HasCheckConstraint("CK_OfflineSigningKeys_Single", $"[Id] = {OfflineSigningKey.SingleId}"));
        builder.Property(k => k.Id).ValueGeneratedNever();
        builder.Property(k => k.Salt).HasMaxLength(OfflineSigningKey.MaxSaltBytes).IsRequired();
        builder.Property(k => k.Iv).HasMaxLength(OfflineSigningKey.IvBytes).IsRequired();
        builder.Property(k => k.Cipher).HasMaxLength(OfflineSigningKey.MaxCipherBytes).IsRequired();
        builder.Property(k => k.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(k => k.UpdatedByName).HasMaxLength(OfflineSigningKey.UpdatedByNameMaxLength).IsRequired();
    }
}

internal sealed class OfflineCodeConfiguration : IEntityTypeConfiguration<OfflineCode>
{
    public void Configure(EntityTypeBuilder<OfflineCode> builder)
    {
        builder.ToTable("OfflineCodes");
        builder.Property(c => c.CustomerName).HasMaxLength(OfflineCode.CustomerNameMaxLength).IsRequired();
        builder.Property(c => c.DeviceId).HasMaxLength(OfflineCode.DeviceIdLength).IsUnicode(false).IsFixedLength();
        builder.Property(c => c.Note).HasMaxLength(OfflineCode.NoteMaxLength);
        builder.Property(c => c.Code).HasMaxLength(OfflineCode.CodeMaxLength).IsUnicode(false).IsRequired();
        builder.Property(c => c.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(c => c.CreatedByName).HasMaxLength(OfflineCode.CreatedByNameMaxLength).IsRequired();

        // A code is kept once, however often the old log is taken in.
        builder.HasIndex(c => c.LicenceId).IsUnique();
        builder.HasIndex(c => c.CreatedAtUtc);
    }
}

internal sealed class OfflinePackageConfiguration : IEntityTypeConfiguration<OfflinePackage>
{
    public void Configure(EntityTypeBuilder<OfflinePackage> builder)
    {
        builder.ToTable("OfflinePackages", t =>
        {
            t.HasCheckConstraint("CK_OfflinePackages_Single", $"[Id] = {OfflinePackage.SingleId}");
            t.HasCheckConstraint("CK_OfflinePackages_Size", $"DATALENGTH([Data]) <= {OfflinePackageFile.MaxBytes}");
        });
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.FileName).HasMaxLength(OfflinePackage.FileNameMaxLength).IsRequired();
        builder.Property(p => p.Sha256).HasMaxLength(OfflinePackage.Sha256Length).IsUnicode(false).IsFixedLength().IsRequired();
        builder.Property(p => p.Data).IsRequired();
        builder.Property(p => p.UploadedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(p => p.UploadedByName).HasMaxLength(OfflinePackage.UploadedByNameMaxLength).IsRequired();
    }
}
