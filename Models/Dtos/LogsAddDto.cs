using BOT_Greg_v2_API.Models.Enums;
using System.ComponentModel.DataAnnotations;

namespace BOT_Greg_v2_API.Models.Dtos;

public class LogsAddDto
{
    public class LogDto
    {
        [Required]
        public DateTimeOffset? Timestamp { get; set; }

        [Required, EnumDataType(typeof(LogSeverity))]
        public LogSeverity? Severity { get; set; }

        [EnumDataType(typeof(LogCategory))]
        public LogCategory Category { get; set; } = LogCategory.Misc;

        public List<string> Tags { get; set; } = new();

        // texts that are too long get cut off, so there is no limit here
        [Required]
        public string Message { get; set; } = null!;

        public string? Exception { get; set; } = null;

        [MaxLength(22)]
        public string? GuildDiscordId { get; set; } = null;
    }

    [Required, EnumDataType(typeof(AppSource))]
    public AppSource? Source { get; set; }

    [Required, MaxLength(Constants.MaxLogsPerRequest)]
    public List<LogDto> Logs { get; set; } = null!;
}
