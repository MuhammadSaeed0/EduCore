using System.Text.Json.Serialization;

namespace EduCore.Domain.Billing;

/// <summary>How the siblings discount is worked out for each monthly charge.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SiblingDiscountKind>))]
public enum SiblingDiscountKind : byte
{
    /// <summary>A share of the fee, in basis points.</summary>
    Percentage = 1,

    /// <summary>An amount in piasters, never more than the fee.</summary>
    Fixed = 2,
}
