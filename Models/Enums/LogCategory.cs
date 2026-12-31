using System.Text.Json.Serialization;

namespace BOT_Greg_v2_API.Models.Enums;

// what happened, so logs can be evaluated later (e. g. failed alerts of a guild). Where it happened is in the tags
// a new category also has to be added to the loggers of the bot and the web app
// saved as a number, so existing values must never change
[JsonConverter(typeof(JsonStringEnumConverter<LogCategory>))]
public enum LogCategory
{
    // everything that does not fit anywhere else
    Misc = 0,

    // an app starts or stops
    Lifecycle = 1,

    CommandUsed = 2,
    CommandFailed = 3,

    // changes on the website, the ones of the bot are commands
    ConfigChanged = 4,

    AlertSent = 5,
    AlertFailed = 6,

    GuildJoined = 7,
    GuildLeft = 8,
    GuildsSynced = 9,

    // creating or deleting a role
    RoleFailed = 10,

    // the alert stream between the api and the bot
    StreamConnection = 11,

    // a request to discord, from the bot / web app to the api, or to a page of the website
    RequestFailed = 12,

    // liquipedia and the vrs ranks
    DataFetchFailed = 13,

    LoginFailed = 14
}
