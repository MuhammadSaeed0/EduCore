namespace EduCore.Domain.Billing;

/// <summary>How a payment was made. Stored as its number; a payment taken before methods existed is cash.</summary>
public enum PaymentMethod
{
    Cash = 1,

    /// <summary>Vodafone Cash or another mobile wallet.</summary>
    Wallet = 2,

    InstaPay = 3,

    BankTransfer = 4,

    Other = 5,
}
