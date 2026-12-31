using BOT_Greg_v2_API.Data;
using BOT_Greg_v2_API.Models.Entities;

namespace BOT_Greg_v2_API.Repos;

public class AlertsGuildHistoryRepo
{
    private readonly BotGregDbContext _db;

    public AlertsGuildHistoryRepo(BotGregDbContext db)
    {
        _db = db;
    }

    public async Task AddBulkAsync(IEnumerable<AlertGuildHistory> alerts)
    {
        _db.AlertsGuildHistory.AddRange(alerts);
        await _db.SaveChangesAsync();
    }
}
