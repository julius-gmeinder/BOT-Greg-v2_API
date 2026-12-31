namespace BOT_Greg_v2_API.Models.Enums;

// saved as a number, so existing values must never change
public enum AuditLogAction
{
    AlertConfigChanged = 0,
    SettingsChanged = 1,
    FilterAdded = 2,
    FilterDeleted = 3,
    RoleLinkAdded = 4,
    RoleLinkDeleted = 5,
    GuildReset = 6
}
