namespace EduCore.Infrastructure.Identity;

/// <summary>How far a manager's say over other accounts reaches. Stored as a number.</summary>
public enum ManagerLevel
{
    /// <summary>Adds and changes employees; every permission, but no say over other managers.</summary>
    Manager = 0,

    /// <summary>Also adds and changes managers. Made a master by the owner.</summary>
    Master = 1,

    /// <summary>The centre's first manager: a master whom nobody else may change. One per centre.</summary>
    Owner = 2,
}

public static class ManagerLevels
{
    public const string Owner = "owner";
    public const string Master = "master";
    public const string Manager = "manager";

    public static string Key(ManagerLevel level) => level switch
    {
        ManagerLevel.Owner => Owner,
        ManagerLevel.Master => Master,
        _ => Manager,
    };

    /// <summary>Whether this manager may add, change or remove other managers.</summary>
    public static bool IsMaster(ManagerLevel level) => level is ManagerLevel.Master or ManagerLevel.Owner;
}
