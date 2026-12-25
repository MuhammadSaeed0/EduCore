namespace EduCore.Domain.OfflineCopies;

/// <summary>
/// The seller's private key for the offline copy's activation codes, sealed (AES-GCM) in the
/// seller's own browser with a passphrase this site never receives. One row at most, the platform's
/// own: no centre reads it, and nothing here can open it.
/// </summary>
public class OfflineSigningKey
{
    public const int SingleId = 1;

    /// <summary>Rounds of PBKDF2-SHA256 between the passphrase and the sealing key.</summary>
    public const int MinIterations = 600_000;
    public const int MaxIterations = 10_000_000;
    public const int MinSaltBytes = 16;
    public const int MaxSaltBytes = 64;
    public const int IvBytes = 12;

    /// <summary>A P-256 key as PKCS #8 is about 140 bytes, and the seal adds 16.</summary>
    public const int MinCipherBytes = 64;
    public const int MaxCipherBytes = 1024;
    public const int UpdatedByNameMaxLength = 150;

    public int Id { get; set; } = SingleId;

    public int Iterations { get; set; }

    public byte[] Salt { get; set; } = [];

    public byte[] Iv { get; set; } = [];

    public byte[] Cipher { get; set; } = [];

    public DateTime UpdatedAtUtc { get; set; }

    public string UpdatedByName { get; set; } = "";
}

/// <summary>
/// An activation code made for a customer of the offline copy. Everything but the note and who
/// kept it is read from the signed code itself. Codes are checked on the customer's device with no
/// server, so a row here is a record: changing or removing it would not change the code.
/// </summary>
public class OfflineCode
{
    public const int CustomerNameMaxLength = 120;
    public const int DeviceIdLength = 16;
    public const int NoteMaxLength = 300;
    public const int CodeMaxLength = 2000;
    public const int CreatedByNameMaxLength = 150;

    public int Id { get; set; }

    /// <summary>The code's own id, inside the signed part.</summary>
    public Guid LicenceId { get; set; }

    public string CustomerName { get; set; } = "";

    /// <summary>The one device the code opens; null when it opens any.</summary>
    public string? DeviceId { get; set; }

    public DateOnly IssuedOn { get; set; }

    /// <summary>The last day the code works; null when it has no end.</summary>
    public DateOnly? ExpiresOn { get; set; }

    public string? Note { get; set; }

    public string Code { get; set; } = "";

    /// <summary>When the code was made; for one taken from the old log, when the log says.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Who made the code here, or who took the old log in.</summary>
    public string CreatedByName { get; set; } = "";
}

/// <summary>The offline copy's ZIP as customers get it. One row at most: the current version.</summary>
public class OfflinePackage
{
    public const int SingleId = 1;
    public const int FileNameMaxLength = 100;
    public const int Sha256Length = 64;
    public const int UploadedByNameMaxLength = 150;

    public int Id { get; set; } = SingleId;

    public string FileName { get; set; } = "";

    public int Size { get; set; }

    /// <summary>Lower-case hex, to compare with what the packaging script printed.</summary>
    public string Sha256 { get; set; } = "";

    public byte[] Data { get; set; } = [];

    public DateTime UploadedAtUtc { get; set; }

    public string UploadedByName { get; set; } = "";
}
