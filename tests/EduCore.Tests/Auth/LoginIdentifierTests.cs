using EduCore.Infrastructure.Identity;

namespace EduCore.Tests.Auth;

public sealed class LoginIdentifierTests
{
    [Theory]
    [InlineData("01000000001", "01000000001")]
    [InlineData(" 0100 000 0001 ", "01000000001")]
    [InlineData("0100-000-0001", "01000000001")]
    [InlineData("(010) 0000.0001", "01000000001")]
    [InlineData("+201000000001", "01000000001")]
    [InlineData("+20 100 000 0001", "01000000001")]
    [InlineData("00201000000001", "01000000001")]
    [InlineData("٠١٠٠٠٠٠٠٠٠١", "01000000001")]
    [InlineData("۰۱۰۰۰۰۰۰۰۰۱", "01000000001")]
    [InlineData("+966501234567", "966501234567")]
    public void Normalizes_phone_numbers(string input, string expected) =>
        Assert.Equal(expected, LoginIdentifier.NormalizePhone(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("1234567")]
    [InlineData("1234567890123456")]
    [InlineData("0100abc0001")]
    [InlineData("0100+0000001")]
    [InlineData("manager@alnoor.test")]
    public void Rejects_values_that_are_not_phone_numbers(string? input) =>
        Assert.Null(LoginIdentifier.NormalizePhone(input));

    [Theory]
    [InlineData("a@b.test", true)]
    [InlineData("01000000001", false)]
    public void Detects_email(string input, bool expected) =>
        Assert.Equal(expected, LoginIdentifier.IsEmail(input));
}
