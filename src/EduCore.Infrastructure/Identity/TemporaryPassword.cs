using System.Security.Cryptography;

namespace EduCore.Infrastructure.Identity;

/// <summary>
/// A password the server made for someone else's account. It is shown once, to the person who reset
/// the account, and is kept nowhere but as the account's hash: never log it or put it in the audit
/// trail. Whoever signs in with it chooses their own first (<see cref="ApplicationUser.MustChangePassword"/>).
/// </summary>
public sealed record TemporaryPassword(string Password)
{
    private const int Groups = 3;
    private const int GroupLength = 4;

    // Easy to read out over the phone: no 0 and o, and no 1, l and i.
    private const string Letters = "abcdefghjkmnpqrstuvwxyz";
    private const string Digits = "23456789";

    /// <summary>Three groups of four, such as <c>k7mp-w3xa-9tqd</c>, always with a letter and a digit.</summary>
    public static TemporaryPassword Generate()
    {
        // About 58 random bits. A draw without a digit or a letter breaks the password rules: draw again.
        string text;
        do
        {
            text = RandomNumberGenerator.GetString(Letters + Digits, Groups * GroupLength);
        }
        while (!text.Any(char.IsAsciiDigit) || !text.Any(char.IsAsciiLetter));

        return new TemporaryPassword(string.Join('-', text.Chunk(GroupLength).Select(group => new string(group))));
    }

    /// <summary>Without the password, so printing the value anywhere gives nothing away.</summary>
    public override string ToString() => nameof(TemporaryPassword);
}
