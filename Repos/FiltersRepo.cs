using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Models.Dtos;
using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace BOT_Greg_v2_API.Repos;

public class FiltersRepo
{
    private readonly BotGregDbContext _db;
    private readonly GuildAuditLogsRepo _auditLogs;

    public FiltersRepo(BotGregDbContext db, GuildAuditLogsRepo auditLogs)
    {
        _db = db;
        _auditLogs = auditLogs;
    }

    public async Task<List<Filter>> GetFiltersAsync(string guildDiscordId)
    {
        return await _db.Filters.Where(x => x.Guild.DiscordId == guildDiscordId).OrderBy(x => x.CreatedAt).ToListAsync();
    }

    public async Task AddFilterAsync(Guild guild, FilterAddDto filterDto)
    {
        Filter filter = new()
        {
            Team = filterDto.Team,
            Event = filterDto.Event,
            EventTier = filterDto.EventTier,
            VrsRank = filterDto.VrsRank,
            HltvCoverage = filterDto.HltvCoverage,
            RoleDiscordId = filterDto.RoleDiscordId,
            Guild = guild
        };

        _db.Filters.Add(filter);
        _auditLogs.Add(guild, AuditLogAction.FilterAdded, null, GetLoggedValues(filter));

        await _db.SaveChangesAsync();
    }

    public async Task<List<string>> RemoveFiltersAsync(FilterDeleteDto filterDto)
    {
        var guildsFilters = await GetFiltersAsync(filterDto.GuildDiscordId);

        var filters = guildsFilters.Where(x => filterDto.FilterIds.Contains(x.Id)).ToList();
        var remainingFilters = guildsFilters.Except(filters).ToList();

        // filters only have a role if the role management is enabled
        // a role that is still used by a remaining filter must not be deleted
        List<string> roleDiscordIdsToDelete = new();

        foreach (var filter in filters)
        {
            if (filter.RoleDiscordId == null)
                continue;

            if (remainingFilters.Any(x => x.RoleDiscordId == filter.RoleDiscordId))
                continue;

            if (!roleDiscordIdsToDelete.Contains(filter.RoleDiscordId))
                roleDiscordIdsToDelete.Add(filter.RoleDiscordId);
        }

        // the roles get deleted, so their links would point to nothing
        var roleLinks = await _db.RoleLinks
            .Where(x => x.Guild.DiscordId == filterDto.GuildDiscordId && roleDiscordIdsToDelete.Contains(x.BotRoleDiscordId))
            .ToListAsync();

        foreach (var filter in filters)
            _auditLogs.Add(filter.Guild, AuditLogAction.FilterDeleted, GetLoggedValues(filter), null);

        _db.Filters.RemoveRange(filters);
        _db.RoleLinks.RemoveRange(roleLinks);

        await _db.SaveChangesAsync();

        return roleDiscordIdsToDelete;
    }

    // the part of a filter that is saved in the audit log
    public static object GetLoggedValues(Filter filter)
    {
        return new
        {
            filter.Team,
            filter.Event,
            filter.EventTier,
            filter.VrsRank,
            filter.HltvCoverage,
            filter.RoleDiscordId
        };
    }
}
