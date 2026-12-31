using System.Text.Json.Serialization;

namespace BOT_Greg_v2_API.Models.Enums;

// saved as a number, so existing values must never change
[JsonConverter(typeof(JsonStringEnumConverter<AppSource>))]
public enum AppSource
{
    Api = 0,
    Bot = 1,
    Web = 2
}
