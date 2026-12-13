namespace EduCore.Domain.Centres;

public enum CentreStatus
{
    /// <summary>The centre can use its tenant functionality.</summary>
    Active = 1,

    /// <summary>The centre is deactivated: its domains resolve but tenant functionality is blocked.</summary>
    Suspended = 2,
}
