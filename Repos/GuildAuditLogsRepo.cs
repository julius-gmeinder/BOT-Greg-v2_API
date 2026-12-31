using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Models.Enums;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BOT_Greg_v2_API.Repos;

public class GuildAuditLogsRepo
{
    private readonly BotGregDbContext _db;
    private readonly IHttpContextAccessor _httpContext;

    // same names as in the json responses of the controllers (camelCase)
    // the default encoder would write "ä" as "\u00E4", which is not readable in the database
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public GuildAuditLogsRepo(BotGregDbContext db, IHttpContextAccessor httpContext)
    {
        _db = db;
        _httpContext = httpContext;
    }

    // compares the properties of both objects, null = did not exist before / does not exist anymore
    // does not save, the caller saves it together with the change itself, so there is never one without the other
    public void Add(Guild guild, AuditLogAction action, object? before, object? after)
    {
        var changes = GetChanges(before, after);

        if (changes.Count == 0)
            return;

        _db.GuildAuditLogs.Add(new GuildAuditLog()
        {
            Action = action,
            Source = GetSource(),
            UserDiscordId = GetHeader(Constants.Headers.UserDiscordId, 22),
            UserName = GetHeader(Constants.Headers.UserName, 64),
            Trigger = GetHeader(Constants.Headers.Trigger, 64),
            Changes = changes.ToJsonString(JsonOptions),
            Guild = guild
        });
    }

    private static JsonObject GetChanges(object? before, object? after)
    {
        var oldValues = ToJsonObject(before);
        var newValues = ToJsonObject(after);
        JsonObject changes = new();

        foreach (string property in oldValues.Select(x => x.Key).Union(newValues.Select(x => x.Key)))
        {
            var oldValue = oldValues[property];
            var newValue = newValues[property];

            if (JsonNode.DeepEquals(oldValue, newValue))
                continue;

            changes[property] = new JsonObject()
            {
                ["old"] = oldValue?.DeepClone(),
                ["new"] = newValue?.DeepClone()
            };
        }

        return changes;
    }

    private static JsonObject ToJsonObject(object? value)
    {
        if (value == null)
            return new JsonObject();

        return JsonSerializer.SerializeToNode(value, JsonOptions)!.AsObject();
    }

    private AppSource GetSource()
    {
        if (Enum.TryParse<AppSource>(GetHeader(Constants.Headers.Source, 16), out var source) && Enum.IsDefined(source))
            return source;

        return AppSource.Api;
    }

    // the values are url encoded, because headers can only contain ascii
    private string? GetHeader(string name, int maxLength)
    {
        string? header = _httpContext.HttpContext?.Request.Headers[name];

        if (string.IsNullOrEmpty(header))
            return null;

        string value = Uri.UnescapeDataString(header);

        return value.Length <= maxLength ? value : value.Substring(0, maxLength);
    }
}
