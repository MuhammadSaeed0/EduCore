namespace EduCore.Infrastructure.Common;

/// <summary>The signed-in user doing an operation, taken from the authentication cookie, never from input.</summary>
public sealed record Actor(int UserId, string Name);
