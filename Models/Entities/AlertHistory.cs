using BOT_Greg_v2_API.Models.Enums;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace BOT_Greg_v2_API.Models.Entities;

// one row per match / result that was already processed, so every alert is only sent once
[Index(nameof(MatchId), nameof(Type), IsUnique = true)]
public class AlertHistory : BaseEntity
{
    [Required, MaxLength(64)]
    public string MatchId { get; set; } = null!;

    // Match or Result, a delay updates the DateTime of the match
    public AlertType Type { get; set; }

    // start time the match had when it was last alerted, used to detect delays (null for results)
    public DateTime? DateTime { get; set; } = null;
}
