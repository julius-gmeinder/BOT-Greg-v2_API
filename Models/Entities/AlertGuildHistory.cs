using BOT_Greg_v2_API.Models.Enums;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace BOT_Greg_v2_API.Models.Entities;

// one row per guild and alert, CreatedAt is the time the alert was sent to the bot
// not unique per match and type, a match can be delayed more than once
[Index(nameof(MatchId))]
public class AlertGuildHistory : BaseEntity
{
    [Required, MaxLength(64)]
    public string MatchId { get; set; } = null!;

    public AlertType Type { get; set; }

    [Required]
    public virtual Guild Guild { get; set; } = null!;
}
