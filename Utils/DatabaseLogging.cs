using BOT_Greg_v2_API.Models.Enums;
using BOT_Greg_v2_API.Services.Logging;

namespace BOT_Greg_v2_API.Utils;

/*
 * Everything related to the logs in the database, registered in the Program.cs next to the console (Logging.cs).
 * Every log call reaches both, so there is no need to log anything twice. A single call can say more about its database log:
 *
 * _logger.LogError(ex, "Sending alerts failed", category: LogCategory.AlertFailed);
 * _logger.LogError(ex, "Saving the logs failed", toDatabase: false);
 *
 * DatabaseLoggingExtensions: the log methods with the additional parameters
 * DatabaseLoggerProvider:    puts the logs of the api into the LogQueue, the LogWriter saves them
 */

public static class DatabaseLoggingExtensions
{
    public static void LogInformation(this ILogger logger, string message, LogCategory category = LogCategory.Misc, bool toDatabase = true)
    {
        Write(logger, LogLevel.Information, null, message, category, toDatabase);
    }

    public static void LogWarning(this ILogger logger, string message, LogCategory category = LogCategory.Misc, bool toDatabase = true)
    {
        Write(logger, LogLevel.Warning, null, message, category, toDatabase);
    }

    public static void LogError(this ILogger logger, string message, LogCategory category = LogCategory.Misc, bool toDatabase = true)
    {
        Write(logger, LogLevel.Error, null, message, category, toDatabase);
    }

    public static void LogError(this ILogger logger, Exception? exception, string message, LogCategory category = LogCategory.Misc, bool toDatabase = true)
    {
        Write(logger, LogLevel.Error, exception, message, category, toDatabase);
    }

    private static void Write(ILogger logger, LogLevel level, Exception? exception, string message, LogCategory category, bool toDatabase)
    {
        logger.Log(level, 0, new DatabaseLogState(message, category, toDatabase), exception, (state, _) => state.Message);
    }
}

public record DatabaseLogState(string Message, LogCategory Category, bool ToDatabase);

// the alias is used in the config: Logging:Database:LogLevel
[ProviderAlias("Database")]
public sealed class DatabaseLoggerProvider : ILoggerProvider
{
    private readonly LogQueue _queue;

    public DatabaseLoggerProvider(LogQueue queue)
    {
        _queue = queue;
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new DatabaseLogger(_queue, LoggingTags.GetTags(categoryName));
    }

    public void Dispose()
    {
    }

    private sealed class DatabaseLogger : ILogger
    {
        private readonly LogQueue _queue;
        private readonly string[] _tags;
        private readonly LogCategory _defaultCategory;

        public DatabaseLogger(LogQueue queue, string[] tags)
        {
            _queue = queue;
            _tags = tags;

            // logs of the framework have no category, the ones of the host are about starting and stopping
            _defaultCategory = tags.Contains("host") ? LogCategory.Lifecycle : LogCategory.Misc;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        // which levels are logged is decided by the filters of the appsettings, same as for the console
        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel != LogLevel.None;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var databaseState = state as DatabaseLogState;

            if (databaseState?.ToDatabase == false)
                return;

            LogCategory category = databaseState?.Category ?? _defaultCategory;

            _queue.Add(DateTime.UtcNow, AppSource.Api, GetSeverity(logLevel), category, _tags, formatter(state, exception), exception?.ToString(), null);
        }

        private static LogSeverity GetSeverity(LogLevel level)
        {
            switch (level)
            {
                case LogLevel.Trace:
                case LogLevel.Debug:
                    return LogSeverity.Debug;
                case LogLevel.Warning:
                    return LogSeverity.Warning;
                case LogLevel.Error:
                    return LogSeverity.Error;
                case LogLevel.Critical:
                    return LogSeverity.Critical;
                default:
                    return LogSeverity.Info;
            }
        }
    }
}
