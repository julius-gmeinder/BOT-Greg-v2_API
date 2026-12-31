using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Models.Enums;
using System.Threading.Channels;

namespace BOT_Greg_v2_API.Services.Logging;

// buffers the logs of all apps until the LogWriter saves them, so logging never waits for the database
public class LogQueue
{
    // the oldest logs are dropped if the database is gone for too long
    private readonly Channel<Log> _logs = Channel.CreateBounded<Log>(new BoundedChannelOptions(Constants.MaxQueuedLogs)
    {
        FullMode = BoundedChannelFullMode.DropOldest
    });

    public ChannelReader<Log> Reader => _logs.Reader;

    public void Add(DateTime timestamp, AppSource source, LogSeverity severity, LogCategory category, IEnumerable<string> tags, string message, string? exception, string? guildDiscordId)
    {
        _logs.Writer.TryWrite(new Log()
        {
            CreatedAt = timestamp,
            Source = source,
            Severity = severity,
            Category = category,
            Tags = CutOff(string.Join(",", tags), 128),
            Message = CutOff(message, 4000),
            Exception = exception == null ? null : CutOff(exception, 8000),
            GuildDiscordId = guildDiscordId
        });
    }

    // a text that does not fit into its column would block all logs that are saved with it
    private static string CutOff(string text, int maxLength)
    {
        if (text.Length <= maxLength)
            return text;

        return text.Substring(0, maxLength);
    }
}
