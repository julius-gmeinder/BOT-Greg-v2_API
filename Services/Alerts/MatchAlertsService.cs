using BOT_Greg_v2_API.Models.Dtos;
using BOT_Greg_v2_API.Models.Entities;
using BOT_Greg_v2_API.Models.Enums;
using BOT_Greg_v2_API.Models.External;
using BOT_Greg_v2_API.Repos;
using BOT_Greg_v2_API.Utils;

namespace BOT_Greg_v2_API.Services.Alerts;

public class MatchAlertsService
{
    private readonly AlertStreamService _stream;
    private readonly AlertsRepo _alerts;
    private readonly AlertsHistoryRepo _history;
    private readonly AlertsGuildHistoryRepo _guildHistory;
    private readonly AlertsHelper _helper;
    private readonly ILogger<MatchAlertsService> _logger;

    public MatchAlertsService(AlertStreamService stream, AlertsRepo alerts, AlertsHistoryRepo history, AlertsGuildHistoryRepo guildHistory, AlertsHelper helper, ILogger<MatchAlertsService> logger)
    {
        _stream = stream;
        _alerts = alerts;
        _history = history;
        _guildHistory = guildHistory;
        _helper = helper;
        _logger = logger;
    }

    public async Task SendMatchAlertsAsync(List<MatchUpcoming> matches, Dictionary<string, Team> teamsByName)
    {
        var startingMatches = await GetStartingMatchesAsync(matches);

        if (startingMatches.Count == 0)
            return;

        var guilds = await _alerts.GetMatchAlertGuildsAsync();
        List<MatchAlertDto> matchAlerts = new();
        List<AlertGuildHistory> guildHistory = new();

        foreach (var match in startingMatches)
        {
            var matchAlert = new MatchAlertDto()
            {
                Match = match
            };

            foreach (var guild in guilds)
            {
                var rolesToPing = _helper.GetRolesToPing(guild, match, teamsByName);

                if (rolesToPing == null)
                    continue;

                matchAlert.Guilds.Add(new MatchAlertDto.GuildData()
                {
                    GuildDiscordId = guild.DiscordId,
                    ChannelDiscordId = guild.MatchAlertsChannelDiscordId!,
                    RoleDiscordIds = rolesToPing
                });

                guildHistory.Add(new AlertGuildHistory()
                {
                    Guild = guild,
                    MatchId = match.MatchId,
                    Type = AlertType.Match
                });
            }

            matchAlerts.Add(matchAlert);
        }

        var alertsToSend = matchAlerts.Where(x => x.Guilds.Count > 0).ToList();
        _logger.LogInformation($"Found {startingMatches.Count} starting matches, sending {alertsToSend.Count} match alerts", category: LogCategory.AlertSent);

        bool botIsConnected = _stream.ClientCount > 0;

        if (alertsToSend.Count > 0)
            _stream.Send(Constants.StreamEvents.MatchAlerts, alertsToSend);

        // matches without any alert are saved too, so every match only gets processed once
        await _history.AddBulkAsync(startingMatches.Select(x => new AlertHistory()
        {
            MatchId = x.MatchId,
            Type = AlertType.Match,
            DateTime = x.DateTime
        }));

        // saved after the history, a problem with the statistics must not cause the same alerts to be sent again
        // without a connected bot nobody received the alerts
        if (botIsConnected)
            await _guildHistory.AddBulkAsync(guildHistory);
    }

    private async Task<List<MatchUpcoming>> GetStartingMatchesAsync(List<MatchUpcoming> matches)
    {
        // matches only contains matches that have not started yet, so the next sync interval is the alert window
        DateTime alertWindowEnd = DateTime.UtcNow.AddMinutes(Constants.SyncCooldownMinutes);

        var startingMatches = matches
            .Where(x => x.DateTime <= alertWindowEnd)
            .Where(x => x.TeamX != null && x.TeamY != null)
            .OrderBy(x => x.DateTime)
            .ToList();

        if (startingMatches.Count == 0)
            return startingMatches;

        var history = await _history.GetHistoryAsync(AlertType.Match, startingMatches.Select(x => x.MatchId));
        var alertedMatchIds = history.Select(x => x.MatchId).ToHashSet();

        return startingMatches.Where(x => !alertedMatchIds.Contains(x.MatchId)).ToList();
    }
}
