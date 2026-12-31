using BOT_Greg_v2_API.Models.Enums;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace BOT_Greg_v2_API.Models.Entities;

// audit log of a guild: who changed what (CreatedAt is when). Rows are only added, never updated
public class GuildAuditLog : BaseEntity
{
    public AuditLogAction Action { get; set; }

    public AppSource Source { get; set; }

    // null if the app did not send a user
    [MaxLength(22)]
    public string? UserDiscordId { get; set; } = null;

    // the name at the time of the change
    [MaxLength(64)]
    public string? UserName { get; set; } = null;

    // what the user did: the command in the bot ("/filters add") or the page and action on the website ("/filters?/add")
    [MaxLength(64)]
    public string? Trigger { get; set; } = null;

    // only the properties that changed: { "alertsPaused": { "old": false, "new": true } }
    [Required, Column(TypeName = "json")]
    public string Changes { get; set; } = null!;

    [Required]
    public virtual Guild Guild { get; set; } = null!;
}
