using BOT_Greg_v2_API.Utils;
using BOT_Greg_v2_API.Models.Enums;
using BOT_Greg_v2_API.Models.External;
using Microsoft.Extensions.Caching.Memory;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using Stream = BOT_Greg_v2_API.Models.External.Stream;

namespace BOT_Greg_v2_API.Services;

public class LiquipediaService
{
    private readonly HttpClient _httpClient;
    private readonly VrsService _vrs;
    private readonly ILogger<LiquipediaService> _logger;
    private readonly IMemoryCache _cache;
    private readonly string _apiKey;

    private static readonly TimeSpan MatchesCacheTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LiveMatchesCacheTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ResultsCacheTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan EventsCacheTime = TimeSpan.FromHours(24);
    private static readonly TimeSpan TeamsCacheTime = TimeSpan.FromHours(24);
    private static readonly TimeSpan FailedCooldown = TimeSpan.FromMinutes(1); // no new request for this long after a failed one
    private static readonly TimeSpan StaleCacheTime = TimeSpan.FromMinutes(30); // how long expired data can still replace a failed request
    private static readonly TimeSpan EventEndCacheTime = TimeSpan.FromHours(24);
    private static readonly TimeSpan EventEndFailedCacheTime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan EventEndTimeout = TimeSpan.FromSeconds(3); // the filters wait for it

    private const int EventsPageSize = 500;
    private const int EventsMaxPages = 10; // safety cap for the paging

    // one per list. Static, because every request gets its own instance of this service
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FetchLocks = new();

    private sealed record CachedList<T>(List<T> Data, DateTime FreshUntil);

    public LiquipediaService(HttpClient httpClient, IConfiguration config, ILogger<LiquipediaService> logger, VrsService vrs, IMemoryCache cache)
    {
        _httpClient = httpClient;
        _logger = logger;
        _vrs = vrs;
        _cache = cache;
        _apiKey = config["ApiKeys:Liquipedia"]!;

        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Apikey", _apiKey);
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("BOT-Greg-v2/1.0 (julius.gmeinder@proton.me)");
    }

    // refetch = true skips the cache and fetches the newest data (which then replaces the cached data)
    // if that fails it returns an empty list and never old data, alerts must not be based on that
    public Task<List<MatchUpcoming>> GetMatchesAsync(bool refetch = false) => GetCachedAsync("lp_matches", MatchesCacheTime, FetchMatchesAsync, refetch);

    public Task<List<MatchLive>> GetLiveMatchesAsync(bool refetch = false) => GetCachedAsync("lp_live", LiveMatchesCacheTime, FetchLiveMatchesAsync, refetch);

    public Task<List<MatchResult>> GetResultsAsync(bool refetch = false) => GetCachedAsync("lp_results", ResultsCacheTime, FetchResultsAsync, refetch);

    public Task<List<Event>> GetEventsAsync(bool refetch = false) => GetCachedAsync("lp_events", EventsCacheTime, FetchEventsAsync, refetch);

    public Task<List<Team>> GetTeamsAsync(bool refetch = false) => GetCachedAsync("lp_teams", TeamsCacheTime, FetchTeamsAsync, refetch);

    // fetch returns null if it failed, an empty list is a normal result (e. g. no match is live)
    private async Task<List<T>> GetCachedAsync<T>(string key, TimeSpan expiration, Func<Task<List<T>?>> fetch, bool refetch)
    {
        if (!refetch && GetFromCache<T>(key) is { } cached)
            return cached;

        // requests at the same time wait for the first one and then use its data
        var fetchLock = FetchLocks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await fetchLock.WaitAsync();

        try
        {
            if (!refetch && GetFromCache<T>(key) is { } fetchedMeanwhile)
                return fetchedMeanwhile;

            List<T>? data = null;

            try
            {
                data = await fetch();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Fetching {key} failed", category: LogCategory.DataFetchFailed);
            }

            if (data == null)
            {
                _cache.Set(GetFailedKey(key), true, FailedCooldown);
                return refetch ? new List<T>() : GetFromCache<T>(key) ?? new List<T>();
            }

            _cache.Set(key, new CachedList<T>(data, DateTime.UtcNow + expiration), expiration + StaleCacheTime);
            _cache.Remove(GetFailedKey(key));

            return data;
        }
        finally
        {
            fetchLock.Release();
        }
    }

    // returns null if the data has to be fetched
    private List<T>? GetFromCache<T>(string key)
    {
        var cached = _cache.Get<CachedList<T>>(key);

        if (cached != null && cached.FreshUntil > DateTime.UtcNow)
            return cached.Data;

        // the last request failed: old data is better than none, and asking again would only use up the rate limit
        if (_cache.TryGetValue(GetFailedKey(key), out _))
            return cached?.Data ?? new List<T>();

        return null;
    }

    private static string GetFailedKey(string key) => $"{key}_failed";


    private async Task<List<MatchUpcoming>?> FetchMatchesAsync()
    {
        List<MatchUpcoming> matches = new();

        string now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss");
        string future = DateTime.UtcNow.AddHours(25).ToString("yyyy-MM-dd HH:mm:ss");

        string conditions = $"[[game::cs2]] AND [[date::>{now}]] AND [[date::<{future}]]";
        string limit = "100";

        string url = $"{Constants.LpApiBaseUrl}/match?wiki=counterstrike&limit={limit}&conditions={Uri.EscapeDataString(conditions)}&order=date%20ASC";

        var response = await _httpClient.GetAsync(url);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError($"Fetching matches failed: {response.StatusCode} - {response.ReasonPhrase}", category: LogCategory.DataFetchFailed);
            return null;
        }

        var data = await response.Content.ReadAsStringAsync();
        using JsonDocument json = JsonDocument.Parse(data);
        //JsonTools.LogJson(json);

        var resultNode = json.RootElement.GetProperty("result");

        foreach (var element in resultNode.EnumerateArray())
        {
            var teamsNode = element.GetProperty("match2opponents");
            var (hltvUrl, faceitUrl) = ParseLinks(element);

            MatchUpcoming match = new()
            {
                MatchId = element.GetProperty("match2id").GetString()!,

                EventId = element.GetProperty("pageid").GetInt32()!,
                EventName = element.GetProperty("tournament").GetString()!,
                EventRelUrl = element.GetProperty("parent").GetString()!,

                DateTime = DateTime.Parse(element.GetProperty("date").GetString()!),
                BestOf = element.GetProperty("bestof").GetInt32(),
                Environment = element.GetProperty("type").GetString()!,
                Stage = element.GetProperty("section").GetString()!,

                LpTier = element.GetProperty("liquipediatier").GetString()!,
                ValveTier = element.GetProperty("publishertier").GetString()!,

                HltvUrl = hltvUrl,
                FaceitUrl = faceitUrl,

                Streams = ParseStreams(element),

                TeamX = ParseTeam(teamsNode[0]),
                TeamY = ParseTeam(teamsNode[1]),
            };

            matches.Add(match);
        }

        return matches;
    }

    private async Task<List<MatchLive>?> FetchLiveMatchesAsync()
    {
        List<MatchLive> matches = new();

        string now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss");
        string past = DateTime.UtcNow.AddHours(-Constants.LiveMatchesLookbackHours).ToString("yyyy-MM-dd HH:mm:ss");

        // the lookback skips stale matches that never got marked as finished
        // without dateexact, matches with a placeholder time would show up as live
        string conditions = $"[[game::cs2]] AND [[finished::0]] AND [[dateexact::1]] AND [[date::<{now}]] AND [[date::>{past}]]";
        string limit = "100";

        string url = $"{Constants.LpApiBaseUrl}/match?wiki=counterstrike&limit={limit}&conditions={Uri.EscapeDataString(conditions)}&order=date%20ASC";

        var response = await _httpClient.GetAsync(url);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError($"Fetching live matches failed: {response.StatusCode} - {response.ReasonPhrase}", category: LogCategory.DataFetchFailed);
            return null;
        }

        var data = await response.Content.ReadAsStringAsync();
        using JsonDocument json = JsonDocument.Parse(data);
        //JsonTools.LogJson(json);

        var resultNode = json.RootElement.GetProperty("result");

        foreach (var element in resultNode.EnumerateArray())
        {
            var teamsNode = element.GetProperty("match2opponents");
            var (hltvUrl, faceitUrl) = ParseLinks(element);
            var (teamXMapScore, teamYMapScore) = ParseMapScore(element, teamsNode);

            MatchLive match = new()
            {
                MatchId = element.GetProperty("match2id").GetString()!,

                EventId = element.GetProperty("pageid").GetInt32()!,
                EventName = element.GetProperty("tournament").GetString()!,
                EventRelUrl = element.GetProperty("parent").GetString()!,

                DateTime = DateTime.Parse(element.GetProperty("date").GetString()!),
                BestOf = element.GetProperty("bestof").GetInt32(),
                Environment = element.GetProperty("type").GetString()!,
                Stage = element.GetProperty("section").GetString()!,

                LpTier = element.GetProperty("liquipediatier").GetString()!,
                ValveTier = element.GetProperty("publishertier").GetString()!,

                HltvUrl = hltvUrl,
                FaceitUrl = faceitUrl,

                Streams = ParseStreams(element),

                TeamX = ParseTeam(teamsNode[0]),
                TeamY = ParseTeam(teamsNode[1]),

                TeamXMapScore = teamXMapScore,
                TeamYMapScore = teamYMapScore,
                Maps = ParseMaps(element)
            };

            matches.Add(match);
        }

        return matches;
    }

    private async Task<List<MatchResult>?> FetchResultsAsync()
    {
        List<MatchResult> results = new();

        string now = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss");
        string past = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd HH:mm:ss");

        string conditions = $"[[game::cs2]] AND [[date::<{now}]] AND [[date::>{past}]] AND [[finished::1]]";
        string limit = "100";

        string url = $"{Constants.LpApiBaseUrl}/match?wiki=counterstrike&limit={limit}&conditions={Uri.EscapeDataString(conditions)}&order=date%20DESC";

        var response = await _httpClient.GetAsync(url);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError($"Fetching results failed: {response.StatusCode} - {response.ReasonPhrase}", category: LogCategory.DataFetchFailed);
            return null;
        }

        var data = await response.Content.ReadAsStringAsync();
        using JsonDocument json = JsonDocument.Parse(data);
        //JsonTools.LogJson(json);

        var resultNode = json.RootElement.GetProperty("result");

        foreach (var element in resultNode.EnumerateArray())
        {
            MatchTeam?[] teams = { null, null };
            var teamsNode = element.GetProperty("match2opponents");

            bool isForfeitMatch = false;
            string? matchWinner = null;

            if (element.TryGetProperty("resulttype", out var resultTypeNode))
            {
                string? rt = resultTypeNode.GetString()?.ToLowerInvariant();
                if (rt == "ff" || rt == "forfeit" || rt == "walkover")
                    isForfeitMatch = true;
            }

            if (element.TryGetProperty("walkover", out var walkoverNode) && !string.IsNullOrWhiteSpace(walkoverNode.GetString()))
            {
                isForfeitMatch = true;
                matchWinner = walkoverNode.GetString();
            }

            if (element.TryGetProperty("winner", out var winnerNode))
            {
                matchWinner = winnerNode.GetString();
            }

            for (int i = 0; i <= 1; i++)
            {
                var teamNode = teamsNode[i];

                string? scoreStr = null;
                if (teamNode.TryGetProperty("score", out var scoreNode))
                {

                    scoreStr = scoreNode.ValueKind == JsonValueKind.Number
                        ? scoreNode.GetInt32().ToString()
                        : scoreNode.GetString()?.ToUpperInvariant();
                }

                string? statusStr = null;
                if (teamNode.TryGetProperty("status", out var statusNode) && statusNode.ValueKind == JsonValueKind.String)
                    statusStr = statusNode.GetString()?.ToUpperInvariant();

                if (scoreStr == "W" || scoreStr == "FF" || statusStr == "W" || statusStr == "FF")
                {
                    isForfeitMatch = true;
                    if (scoreStr == "W" || statusStr == "W")
                        matchWinner = (i + 1).ToString();
                }

                teams[i] = ParseTeam(teamNode);
            }

            var (hltvUrl, faceitUrl) = ParseLinks(element);
            List<Map> maps = ParseMaps(element);

            // not counted from the round scores, a forfeited map has a winner but no rounds
            var (teamXMapScore, teamYMapScore) = ParseMapScore(element, teamsNode);

            if (isForfeitMatch)
            {
                teamXMapScore = matchWinner == "1" ? 1 : 0;
                teamYMapScore = matchWinner == "2" ? 1 : 0;
            }

            MatchResult match = new()
            {
                MatchId = element.GetProperty("match2id").GetString()!,

                EventId = element.GetProperty("pageid").GetInt32()!,
                EventName = element.GetProperty("tournament").GetString()!,
                EventRelUrl = element.GetProperty("parent").GetString()!,

                DateTime = DateTime.Parse(element.GetProperty("date").GetString()!),
                BestOf = element.GetProperty("bestof").GetInt32(),
                Environment = element.GetProperty("type").GetString()!,
                Stage = element.GetProperty("section").GetString()!,

                LpTier = element.GetProperty("liquipediatier").GetString()!,
                ValveTier = element.GetProperty("publishertier").GetString()!,

                HltvUrl = hltvUrl,
                FaceitUrl = faceitUrl,

                TeamX = teams[0],
                TeamY = teams[1],

                TeamXMapScore = teamXMapScore,
                TeamYMapScore = teamYMapScore,
                isForfeit = isForfeitMatch,
                Maps = maps
            };

            results.Add(match);
        }

        return results;
    }

    private static List<Stream> ParseStreams(JsonElement element)
    {
        List<Stream> streams = new();
        var streamNode = element.GetProperty("stream");

        HashSet<(StreamPlatform, string)> seenStreams = new();

        // if an object is empty, php serializes it as an empty array [] instead of an empty object {}
        if (streamNode.ValueKind != JsonValueKind.Array)
        {
            foreach (var streamElement in streamNode.EnumerateObject())
            {
                string platformString = streamElement.Name.Split('_')[0];

                if (!Enum.TryParse<StreamPlatform>(platformString, ignoreCase: true, out var platform))
                    continue;

                string channel = streamElement.Value.GetString()!;

                if (seenStreams.Add((platform, channel)))
                {
                    streams.Add(new Stream
                    {
                        Platform = platform,
                        Channel = channel
                    });
                }

            }
        }

        return streams;
    }

    // returns null if the opponent is not a team (e. g. tbd)
    private static MatchTeam? ParseTeam(JsonElement teamNode)
    {
        if (teamNode.GetProperty("type").GetString() != "team")
            return null;

        return new MatchTeam()
        {
            Name = teamNode.GetProperty("teamtemplate").GetProperty("name").GetString()!,
            NameShort = teamNode.GetProperty("teamtemplate").GetProperty("shortname").GetString()!,
            Players = teamNode.GetProperty("match2players").EnumerateArray().Select(p => new MatchPlayer
            {
                Name = p.GetProperty("name").GetString()!,
                Country = p.GetProperty("flag").GetString()!,
            }).ToList()
        };
    }

    private static (string? HltvUrl, string? FaceitUrl) ParseLinks(JsonElement element)
    {
        string? hltvUrl = null;
        string? faceitUrl = null;
        var linksNode = element.GetProperty("links");

        if (linksNode.ValueKind != JsonValueKind.Array)
        {
            if (linksNode.TryGetProperty("hltv", out var hltvProperty))
                hltvUrl = hltvProperty.GetProperty("1").GetProperty("1").GetString();

            if (linksNode.TryGetProperty("faceit", out var faceitProperty))
                faceitUrl = faceitProperty.GetProperty("1").GetProperty("1").GetString();
        }

        return (hltvUrl, faceitUrl);
    }

    private static List<Map> ParseMaps(JsonElement element)
    {
        List<Map> maps = new();

        if (element.TryGetProperty("match2games", out var gamesNode) && gamesNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var gameNode in gamesNode.EnumerateArray())
            {
                int[] mapScores = { 0, 0 };

                if (gameNode.TryGetProperty("scores", out var scoresNode) && scoresNode.ValueKind == JsonValueKind.Array)
                {
                    int index = 0;
                    foreach (var score in scoresNode.EnumerateArray())
                    {
                        if (index <= 1)
                        {
                            if (score.ValueKind == JsonValueKind.Number)
                                mapScores[index] = score.GetInt32();
                            else if (score.ValueKind == JsonValueKind.String)
                                int.TryParse(score.GetString(), out mapScores[index]);
                        }

                        index++;
                    }
                }

                // liquipedia sets the scores of a forfeited map to -1
                bool mapForfeited = mapScores[0] < 0 || mapScores[1] < 0;

                bool mapPlayed = !mapForfeited
                                && ((gameNode.TryGetProperty("winner", out var winnerProp) && !string.IsNullOrWhiteSpace(winnerProp.GetString()))
                                || mapScores[0] > 0
                                || mapScores[1] > 0);

                maps.Add(new Map
                {
                    Name = gameNode.TryGetProperty("map", out var mapProp) ? mapProp.GetString()! : "Unknown",
                    TeamXScore = mapPlayed ? mapScores[0] : null,
                    TeamYScore = mapPlayed ? mapScores[1] : null
                });
            }
        }

        return maps;
    }

    // maps won so far: the score of the opponents is preferred, the finished games are the fallback
    private static (int TeamX, int TeamY) ParseMapScore(JsonElement element, JsonElement teamsNode)
    {
        int?[] scores = { null, null };

        for (int i = 0; i <= 1; i++)
        {
            if (teamsNode[i].TryGetProperty("score", out var scoreNode) && scoreNode.ValueKind == JsonValueKind.Number
                && scoreNode.TryGetInt32(out int score) && score >= 0)
            {
                scores[i] = score;
            }
        }

        if (scores[0] != null && scores[1] != null)
            return (scores[0]!.Value, scores[1]!.Value);

        int teamXWins = 0;
        int teamYWins = 0;

        if (element.TryGetProperty("match2games", out var gamesNode) && gamesNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var gameNode in gamesNode.EnumerateArray())
            {
                // a map in progress has scores but no winner yet, so only the winner counts
                if (!gameNode.TryGetProperty("winner", out var winnerProp))
                    continue;

                string? winner = winnerProp.ValueKind == JsonValueKind.Number ? winnerProp.GetRawText() : winnerProp.GetString();

                if (winner == "1")
                    teamXWins++;
                else if (winner == "2")
                    teamYWins++;
            }
        }

        return (teamXWins, teamYWins);
    }

    private async Task<List<Event>?> FetchEventsAsync()
    {
        List<Event> events = new();

        string now = DateTime.UtcNow.ToString("yyyy-MM-dd");
        string past = DateTime.UtcNow.AddDays(-14).ToString("yyyy-MM-dd"); // restricting startdate, to filter "event-groups"
        string horizon = DateTime.UtcNow.AddMonths(Constants.EventsHorizonMonths).ToString("yyyy-MM-dd");

        // canceled events keep their dates on liquipedia, only their status tells them apart
        string conditions = $"[[game::cs2]] AND [[enddate::>{now}]] AND [[startdate::>{past}]] AND [[startdate::<{horizon}]] AND [[status::!cancelled]]";

        for (int page = 0; page < EventsMaxPages; page++)
        {
            // the name is the tiebreaker, so the pages stay stable if events share a start date
            string url = $"{Constants.LpApiBaseUrl}/tournament?wiki=counterstrike&limit={EventsPageSize}&offset={page * EventsPageSize}&conditions={Uri.EscapeDataString(conditions)}&order=startdate%20ASC,pagename%20ASC";

            var response = await _httpClient.GetAsync(url);

            if (!response.IsSuccessStatusCode)
            {
                // a partial list would be cached for 24 hours, so a failed page fails everything
                _logger.LogError($"Fetching events failed: {response.StatusCode} - {response.ReasonPhrase}", category: LogCategory.DataFetchFailed);
                return null;
            }

            var data = await response.Content.ReadAsStringAsync();
            using JsonDocument json = JsonDocument.Parse(data);
            //JsonTools.LogJson(json);

            var resultNode = json.RootElement.GetProperty("result");
            int count = 0;

            foreach (var element in resultNode.EnumerateArray())
            {
                count++;

                // fallback for spellings the condition does not catch ("canceled")
                if (IsCanceled(element))
                    continue;

                events.Add(ParseEvent(element));
            }

            if (count < EventsPageSize)
                break;
        }

        // there are always events, so an empty list is not worth 24 hours in the cache
        return events.Count > 0 ? events : null;
    }

    // the cached events are not enough to know this: they miss events that started more than 14 days ago or end today
    // never throws, events without a known end date are not part of the result
    public async Task<HashSet<string>> GetEndedEventNamesAsync(IEnumerable<string> eventNames)
    {
        var names = eventNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var missingNames = names.Where(name => !_cache.TryGetValue(GetEventEndKey(name), out _)).ToList();

        if (missingNames.Count > 0)
        {
            var endDates = await FetchEventEndDatesAsync(missingNames);

            // unknown events are cached too (as null), a failed request only for a short time
            foreach (var name in missingNames)
                _cache.Set(GetEventEndKey(name), endDates?.GetValueOrDefault(name), endDates == null ? EventEndFailedCacheTime : EventEndCacheTime);
        }

        return names
            .Where(name => _cache.Get<DateTime?>(GetEventEndKey(name))?.Date < DateTime.UtcNow.Date)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string GetEventEndKey(string eventName) => $"lp_event_end_{eventName.ToLowerInvariant()}";

    // returns null if the request failed
    private async Task<Dictionary<string, DateTime?>?> FetchEventEndDatesAsync(List<string> eventNames)
    {
        Dictionary<string, DateTime?> endDates = new(StringComparer.OrdinalIgnoreCase);

        string nameFilter = string.Join(" OR ", eventNames.Select(name => $"[[name::{name}]]"));
        string conditions = $"[[game::cs2]] AND ({nameFilter})";
        string url = $"{Constants.LpApiBaseUrl}/tournament?wiki=counterstrike&query=name,enddate&limit=100&conditions={Uri.EscapeDataString(conditions)}&order=enddate%20DESC";

        try
        {
            using CancellationTokenSource timeout = new(EventEndTimeout);
            var response = await _httpClient.GetAsync(url, timeout.Token);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError($"Fetching event end dates failed: {response.StatusCode} - {response.ReasonPhrase}", category: LogCategory.DataFetchFailed);
                return null;
            }

            using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));

            foreach (var element in json.RootElement.GetProperty("result").EnumerateArray())
            {
                DateTime? endDate = DateTime.TryParse(element.GetProperty("enddate").GetString(), out var parsed) ? parsed : null;

                // newest first, so an older event with the same name is ignored
                endDates.TryAdd(element.GetProperty("name").GetString()!, endDate);
            }

            return endDates;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fetching event end dates failed", category: LogCategory.DataFetchFailed);
            return null;
        }
    }

    private static bool IsCanceled(JsonElement element)
    {
        return element.TryGetProperty("status", out var statusNode)
            && statusNode.ValueKind == JsonValueKind.String
            && statusNode.GetString()!.Contains("cancel", StringComparison.OrdinalIgnoreCase);
    }

    private static Event ParseEvent(JsonElement element)
    {
        string lpTier = element.GetProperty("liquipediatier").GetString()!;
        string valveTier = element.GetProperty("publishertier").GetString()!;
        // a non numeric tier must not break the whole fetch (-1 is not part of the enum)
        int tier = valveTier == "Major Championship" ? 0 : (int.TryParse(lpTier, out int parsedTier) ? parsedTier : -1);

        var locationNode = element.GetProperty("locations");
        string? region = null;
        string? country = null;
        string? city = null;

        if (locationNode.ValueKind != JsonValueKind.Array)
        {
            region = locationNode.TryGetProperty("region1", out var regionProp) ? regionProp.GetString() : null;

            string? countryCode = locationNode.TryGetProperty("country1", out var countryProp) ? countryProp.GetString() : null;
            country = CountryMapper.GetName(countryCode);

            city = locationNode.TryGetProperty("city1", out var cityProp) ? cityProp.GetString() : null;
        }

        return new Event()
        {
            EventId = element.GetProperty("pageid").GetInt32(),
            EventName = element.GetProperty("name").GetString()!,
            EventRelUrl = element.GetProperty("pagename").GetString()!,

            StartDate = element.TryGetProperty("startdate", out var sdProp) && DateTime.TryParse(sdProp.GetString(), out var sd) ? sd : null,
            EndDate = element.TryGetProperty("enddate", out var edProp) && DateTime.TryParse(edProp.GetString(), out var ed) ? ed : null,

            Environment = element.GetProperty("type").GetString()!,

            Tier = (EventTier)tier,
            LpTier = lpTier,
            ValveTier = valveTier,

            PrizePool = element.TryGetProperty("prizepool", out var ppProp) && ppProp.ValueKind == JsonValueKind.Number ? ppProp.GetDouble() : null,
            TeamsAttending = element.TryGetProperty("participantsnumber", out var partProp) && partProp.TryGetInt32(out var count) && count > 0 ? count : null,

            Region = region,
            Country = country,
            City = city
        };
    }

    private async Task<List<Team>?> FetchTeamsAsync()
    {
        List<Team> teams = new();

        var vrsTeams = await _vrs.GetVrsTeamsAsync();

        if (vrsTeams.Count == 0)
            return null;

        var squads = await GetSquadPlayersAsync();

        if (squads == null)
            return null;

        var vrsByPage = MatchSquadsToVrs(squads, vrsTeams);

        // chunked to keep the url short
        foreach (var pageNames in vrsByPage.Keys.Chunk(50))
        {
            var teamsOfChunk = await GetTeamsByPageNamesAsync(pageNames, vrsByPage);

            // a partial list would be cached for 24 hours, so a failed chunk fails everything
            if (teamsOfChunk == null)
                return null;

            teams.AddRange(teamsOfChunk);
        }

        // there are always teams, same as with the events
        return teams.Count > 0 ? teams.OrderBy(t => t.Vrs?.Rank ?? int.MaxValue).ToList() : null;
    }

    // returns null if the request failed
    private async Task<List<Team>?> GetTeamsByPageNamesAsync(string[] pageNames, Dictionary<string, TeamVrs> vrsByPage)
    {
        List<Team> teams = new();

        string pageFilter = string.Join(" OR ", pageNames.Select(p => $"[[pagename::{p}]]"));
        string conditions = $"[[status::active]] AND ({pageFilter})";
        string limit = "100";

        string url = $"{Constants.LpApiBaseUrl}/team?wiki=counterstrike&limit={limit}&conditions={Uri.EscapeDataString(conditions)}&order=name%20ASC";

        var response = await _httpClient.GetAsync(url);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError($"Fetching teams failed: {response.StatusCode} - {response.ReasonPhrase}", category: LogCategory.DataFetchFailed);
            return null;
        }

        var data = await response.Content.ReadAsStringAsync();
        using JsonDocument json = JsonDocument.Parse(data);
        //JsonTools.LogJson(json);

        var resultNode = json.RootElement.GetProperty("result");

        foreach (var element in resultNode.EnumerateArray())
        {
            string? region = null;
            string? country = null;

            if (element.TryGetProperty("location", out var locationNode))
            {
                // Some endpoints return location as an object, others as a raw string flag code 
                if (locationNode.ValueKind == JsonValueKind.Object)
                {
                    region = locationNode.TryGetProperty("region", out var rProp) ? rProp.GetString() : null;

                    string? countryCode = locationNode.TryGetProperty("country", out var ccProp) ? ccProp.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(countryCode))
                        country = CountryMapper.GetName(countryCode);
                }
                else if (locationNode.ValueKind == JsonValueKind.String)
                {
                    string? countryCode = locationNode.GetString();
                    if (!string.IsNullOrWhiteSpace(countryCode))
                        country = CountryMapper.GetName(countryCode);
                }
            }

            string lpRelativeUrl = element.GetProperty("pagename").GetString()!;
            vrsByPage.TryGetValue(lpRelativeUrl, out var vrsTeam);

            Team team = new()
            {
                TeamId = element.GetProperty("pageid").GetInt32(),
                Name = element.GetProperty("name").GetString()!,
                RelUrl = lpRelativeUrl,

                NameShort = element.TryGetProperty("shortname", out var snProp) ? snProp.GetString() : null,

                Region = region,
                Country = country,

                Vrs = vrsTeam
            };

            teams.Add(team);
        }

        return teams;
    }

    // returns null if a request failed
    private async Task<Dictionary<string, HashSet<string>>?> GetSquadPlayersAsync()
    {
        Dictionary<string, HashSet<string>> squads = new(StringComparer.OrdinalIgnoreCase);

        const int limit = 1000; // max page size of the liquipedia api
        string conditions = "[[type::player]] AND [[status::active]]";

        for (int offset = 0; ; offset += limit)
        {
            string url = $"{Constants.LpApiBaseUrl}/squadplayer?wiki=counterstrike&query=pagename,id&limit={limit}&offset={offset}&conditions={Uri.EscapeDataString(conditions)}&order=pagename%20ASC,id%20ASC";

            var response = await _httpClient.GetAsync(url);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError($"Fetching squad players failed: {response.StatusCode} - {response.ReasonPhrase}", category: LogCategory.DataFetchFailed);
                return null;
            }

            var data = await response.Content.ReadAsStringAsync();
            using JsonDocument json = JsonDocument.Parse(data);

            int count = 0;

            foreach (var element in json.RootElement.GetProperty("result").EnumerateArray())
            {
                count++;

                string? pageName = element.GetProperty("pagename").GetString();
                string? player = element.GetProperty("id").GetString();

                if (string.IsNullOrWhiteSpace(pageName) || string.IsNullOrWhiteSpace(player))
                    continue;

                if (!squads.ContainsKey(pageName))
                    squads[pageName] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                squads[pageName].Add(player.Trim());
            }

            if (count < limit)
                break;
        }

        return squads;
    }

    private Dictionary<string, TeamVrs> MatchSquadsToVrs(Dictionary<string, HashSet<string>> squads, List<TeamVrs> vrsTeams)
    {
        Dictionary<string, TeamVrs> matches = new(StringComparer.OrdinalIgnoreCase);
        int minOverlap = 3;

        foreach (var vrsTeam in vrsTeams)
        {
            string? bestPage = null;
            int bestOverlap = 0;

            foreach (var (page, players) in squads)
            {
                int overlap = vrsTeam.Players.Count(players.Contains);

                if (overlap >= minOverlap && overlap > bestOverlap)
                {
                    bestPage = page;
                    bestOverlap = overlap;
                }
            }

            // vrs teams are ordered by rank, so the better ranked team keeps the page
            if (bestPage != null)
                matches.TryAdd(bestPage, vrsTeam);
        }

        return matches;
    }
}
