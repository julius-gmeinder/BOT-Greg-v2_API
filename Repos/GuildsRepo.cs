using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Models.Dtos;
using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace BOT_Greg_v2_API.Repos;

public class GuildsRepo
{
    private readonly BotGregDbContext _db;
    private readonly GuildAuditLogsRepo _auditLogs;

    public GuildsRepo(BotGregDbContext db, GuildAuditLogsRepo auditLogs)
    {
        _db = db;
        _auditLogs = auditLogs;
    }

    public async Task<List<Guild>> GetGuildsAsync()
    {
        return await _db.Guilds.ToListAsync();
    }

    public async Task<Guild?> GetGuildAsync(string guildDiscordId)
    {
        return await _db.Guilds.FirstOrDefaultAsync(x => x.DiscordId == guildDiscordId);
    }

    public async Task<List<string>> GetKnownGuildDiscordIdsAsync(List<string> guildDiscordIds)
    {
        // only the ids are selected, loading whole guilds is not needed to know that they exist
        return await _db.Guilds
            .Where(x => guildDiscordIds.Contains(x.DiscordId))
            .Select(x => x.DiscordId)
            .ToListAsync();
    }

    public async Task AddGuildAsync(GuildDataDto guildDto)
    {
        _db.Guilds.Add(CreateGuild(guildDto));
        await _db.SaveChangesAsync();
    }

    public async Task RemoveGuildAsync(Guild guild)
    {
        // settings, filters and role links are removed by the database (cascade delete)
        _db.Guilds.Remove(guild);
        await _db.SaveChangesAsync();
    }

    public async Task ResetGuildAsync(Guild guild)
    {
        var before = GetLoggedValues(guild, guild.Filters, guild.RoleLinks);

        _db.Filters.RemoveRange(guild.Filters.ToList());
        _db.RoleLinks.RemoveRange(guild.RoleLinks.ToList());

        // a reset guild is in the same state as a guild that just got added
        var defaultFilter = CreateDefaultFilter(guild);
        _db.Filters.Add(defaultFilter);

        guild.AlertRoleDiscordId = null;

        // alerts
        guild.MatchAlertsChannelDiscordId = null;
        guild.ResultAlertsChannelDiscordId = null;

        // settings
        guild.Settings.AlertsPaused = false;
        guild.Settings.MentionOnDelays = false;
        guild.Settings.MentionOnResults = true;
        guild.Settings.CensorResults = false;
        guild.Settings.RoleManagement = false;

        _auditLogs.Add(guild, AuditLogAction.GuildReset, before, GetLoggedValues(guild, new() { defaultFilter }, new()));

        await _db.SaveChangesAsync();
    }

    // everything a reset changes, for the audit log
    private object GetLoggedValues(Guild guild, List<Filter> filters, List<RoleLink> roleLinks)
    {
        return new
        {
            // same names as in the alert config, so a property is always called the same
            MatchAlertChannelDiscordId = guild.MatchAlertsChannelDiscordId,
            ResultAlertChannelDiscordId = guild.ResultAlertsChannelDiscordId,
            guild.AlertRoleDiscordId,
            guild.Settings.AlertsPaused,
            guild.Settings.MentionOnDelays,
            guild.Settings.MentionOnResults,
            guild.Settings.CensorResults,
            guild.Settings.RoleManagement,
            Filters = filters.OrderBy(x => x.CreatedAt).Select(FiltersRepo.GetLoggedValues).ToList(),
            RoleLinks = roleLinks.OrderBy(x => x.CreatedAt).Select(RoleLinksRepo.GetLoggedValues).ToList()
        };
    }

    // adds new guilds, updates existing guilds and removes guilds that are not part of the list anymore
    public async Task<List<GuildDataDto>> SyncGuildsAsync(List<GuildDataDto> allGuilds)
    {
        List<GuildDataDto> guildsAdded = new();

        var guildsInDb = (await GetGuildsAsync()).ToDictionary(x => x.DiscordId);

        foreach (var guildDto in allGuilds.DistinctBy(x => x.GuildDiscordId))
        {
            // removing the existing guilds from the dictionary leaves only the guilds to delete at the end
            if (guildsInDb.Remove(guildDto.GuildDiscordId, out var existingGuild))
            {
                existingGuild.GuildName = guildDto.GuildName;
                existingGuild.GuildMemberCount = guildDto.GuildMemberCount;
            }
            else
            {
                _db.Guilds.Add(CreateGuild(guildDto));
                guildsAdded.Add(guildDto);
            }
        }

        _db.Guilds.RemoveRange(guildsInDb.Values);

        await _db.SaveChangesAsync();
        return guildsAdded;
    }

    public AlertConfigDto GetGuildsConfig(Guild guild)
    {
        return new AlertConfigDto()
        {
            MatchAlertChannelDiscordId = guild.MatchAlertsChannelDiscordId,
            ResultAlertChannelDiscordId = guild.ResultAlertsChannelDiscordId,
            AlertRoleDiscordId = guild.AlertRoleDiscordId
        };
    }

    public async Task<AlertConfigDto> SetGuildsConfigAsync(Guild guild, AlertConfigDto configDto)
    {
        var oldConfig = GetGuildsConfig(guild);

        guild.MatchAlertsChannelDiscordId = configDto.MatchAlertChannelDiscordId;
        guild.ResultAlertsChannelDiscordId = configDto.ResultAlertChannelDiscordId;

        // the alert role can only be replaced, not removed (it gets removed when the role management is disabled)
        // the controller makes sure, that it is only set if the role management is enabled
        if (configDto.AlertRoleDiscordId != null)
            guild.AlertRoleDiscordId = configDto.AlertRoleDiscordId;

        var newConfig = GetGuildsConfig(guild);
        _auditLogs.Add(guild, AuditLogAction.AlertConfigChanged, oldConfig, newConfig);

        await _db.SaveChangesAsync();
        return newConfig;
    }

    public GuildSettingsDto GetGuildsSettings(Guild guild)
    {
        return new GuildSettingsDto()
        {
            AlertsPaused = guild.Settings.AlertsPaused,
            MentionOnDelays = guild.Settings.MentionOnDelays,
            MentionOnResults = guild.Settings.MentionOnResults,
            CensorResults = guild.Settings.CensorResults,
            RoleManagement = guild.Settings.RoleManagement
        };
    }

    // the role management is not set here, as roles have to be saved / removed with it (see RolesRepo)
    // does not save, the caller saves it together with the role management
    public void SetGuildsSettings(Guild guild, GuildSettingsDto settingsDto)
    {
        guild.Settings.AlertsPaused = settingsDto.AlertsPaused;
        guild.Settings.MentionOnDelays = settingsDto.MentionOnDelays;
        guild.Settings.MentionOnResults = settingsDto.MentionOnResults;
        guild.Settings.CensorResults = settingsDto.CensorResults;
    }

    private Guild CreateGuild(GuildDataDto guildDto)
    {
        Guild guild = new()
        {
            DiscordId = guildDto.GuildDiscordId,
            GuildName = guildDto.GuildName,
            GuildMemberCount = guildDto.GuildMemberCount,
            Settings = new GuildSettings()
        };

        guild.Filters.Add(CreateDefaultFilter(guild));

        return guild;
    }

    // liquipedia covers a lot more matches than hltv did, so every new guild starts with a filter for the matches that are also covered by hltv
    // it is a normal filter, that can be deleted like every other filter (a guild without filters gets all matches)
    // it has no role, because the role management of a new guild is disabled
    private Filter CreateDefaultFilter(Guild guild)
    {
        return new Filter()
        {
            HltvCoverage = true,
            Guild = guild
        };
    }
}
