using System.Text.Json.Serialization;

namespace BOT_Greg_v2_API.Models.Enums;

// same levels in all apps, bot and web only use Info, Warning and Error
// saved as a number, so existing values must never change
[JsonConverter(typeof(JsonStringEnumConverter<LogSeverity>))]
public enum LogSeverity
{
    Debug = 0,
    Info = 1,
    Warning = 2,
    Error = 3,
    Critical = 4
}
