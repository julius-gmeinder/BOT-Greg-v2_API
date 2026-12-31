using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace BOT_Greg_v2_API.Repos;

public class AlertsHistoryRepo
{
    private readonly BotGregDbContext _db;

    public AlertsHistoryRepo(BotGregDbContext db)
    {
        _db = db;
    }

    public async Task<List<AlertHistory>> GetHistoryAsync(AlertType type, IEnumerable<string> matchIds)
    {
        return await _db.AlertsHistory.Where(x => x.Type == type && matchIds.Contains(x.MatchId)).ToListAsync();
    }

    public async Task AddBulkAsync(IEnumerable<AlertHistory> alerts)
    {
        _db.AlertsHistory.AddRange(alerts);
        await _db.SaveChangesAsync();
    }

    public async Task SaveChangesAsync()
    {
        await _db.SaveChangesAsync();
    }
}
