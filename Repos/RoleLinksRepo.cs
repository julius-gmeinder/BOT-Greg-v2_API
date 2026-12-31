using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Models.Dtos;
using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace BOT_Greg_v2_API.Repos;

public class RoleLinksRepo
{
    private readonly BotGregDbContext _db;
    private readonly RolesRepo _roles;
    private readonly GuildAuditLogsRepo _auditLogs;

    public RoleLinksRepo(BotGregDbContext db, RolesRepo roles, GuildAuditLogsRepo auditLogs)
    {
        _db = db;
        _roles = roles;
        _auditLogs = auditLogs;
    }

    public async Task<List<RoleLink>> GetRoleLinksAsync(string guildDiscordId)
    {
        return await _db.RoleLinks.Where(x => x.Guild.DiscordId == guildDiscordId).ToListAsync();
    }

    public async Task<RoleLink?> GetRoleLinkAsync(string botRoleDiscordId, string linkedRoleDiscordId)
    {
        return await _db.RoleLinks.FirstOrDefaultAsync(x => x.BotRoleDiscordId == botRoleDiscordId && x.LinkedRoleDiscordId == linkedRoleDiscordId);
    }

    public async Task LinkRolesAsync(Guild guild, RoleLinkAddDto linkDto)
    {
        RoleLink link = new()
        {
            BotRoleDiscordId = linkDto.BotRoleDiscordId,
            LinkedRoleDiscordId = linkDto.LinkedRoleDiscordId,
            Guild = guild
        };

        _db.RoleLinks.Add(link);
        _auditLogs.Add(guild, AuditLogAction.RoleLinkAdded, null, GetLoggedValues(link));

        await _db.SaveChangesAsync();
    }

    public async Task UnlinkRolesAsync(RoleLink link)
    {
        _auditLogs.Add(link.Guild, AuditLogAction.RoleLinkDeleted, GetLoggedValues(link), null);
        _db.RoleLinks.Remove(link);
        await _db.SaveChangesAsync();
    }

    // the part of a role link that is saved in the audit log
    public static object GetLoggedValues(RoleLink link)
    {
        return new
        {
            link.BotRoleDiscordId,
            link.LinkedRoleDiscordId
        };
    }

    public async Task<List<string>> GetLinkedRoleDiscordIdsAsync(string botRoleDiscordId)
    {
        return await _db.RoleLinks.Where(x => x.BotRoleDiscordId == botRoleDiscordId).Select(x => x.LinkedRoleDiscordId).ToListAsync();
    }

    public List<string> GetDistinctLinkedBotRoleDiscordIds(Guild guild)
    {
        return guild.RoleLinks.Select(x => x.BotRoleDiscordId).Distinct().ToList();
    }

    public List<RoleLinksTreeItemDto> GetRoleLinksTree(Guild guild)
    {
        List<RoleLinksTreeItemDto> tree = new();

        foreach (var botRoleDiscordId in _roles.GetAllRoleDiscordIds(guild))
        {
            tree.Add(new RoleLinksTreeItemDto()
            {
                BotRoleDiscordId = botRoleDiscordId,
                LinkedRoleDiscordIds = guild.RoleLinks.Where(x => x.BotRoleDiscordId == botRoleDiscordId).Select(x => x.LinkedRoleDiscordId).ToList()
            });
        }

        return tree;
    }
}
