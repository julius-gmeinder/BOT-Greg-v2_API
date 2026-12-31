using BOT_Greg_v2_API.Models.Enums;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;

namespace BOT_Greg_v2_API.Models.Entities;

// CreatedAt is when it was logged, not when it was saved (logs are saved in batches)
[Index(nameof(CreatedAt))]
[Index(nameof(GuildDiscordId), nameof(Category), nameof(CreatedAt))]
public class Log : BaseEntity
{
    public AppSource Source { get; set; }

    public LogSeverity Severity { get; set; }

    public LogCategory Category { get; set; }

    // comma separated, e. g. "alerts,matches"
    [Required, MaxLength(128)]
    public string Tags { get; set; } = null!;

    [Required, MaxLength(4000)]
    public string Message { get; set; } = null!;

    // exception with its stack trace
    [MaxLength(8000)]
    public string? Exception { get; set; } = null;

    // no relation to the guild: most logs have none, and logs of a removed guild stay until they are too old
    [MaxLength(22)]
    public string? GuildDiscordId { get; set; } = null;
}
