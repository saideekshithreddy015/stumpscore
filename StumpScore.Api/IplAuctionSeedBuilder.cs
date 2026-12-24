using System.Text.Json;

public sealed record IplAuctionSeed(List<AuctionPlayer> AuctionLots, List<AuctionPlayer> RetainedPlayers, List<AuctionTeam> Teams);

public static class IplAuctionSeedBuilder
{
    private static string Text(JsonElement row, string name, string fallback = "") =>
        row.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString() : fallback;

    private static string Normalize(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private static int Number(JsonElement row, string name, int fallback = 0) =>
        int.TryParse(Text(row, name), out var value) ? value : fallback;

    private static decimal Decimal(JsonElement row, string name, decimal fallback = 0) =>
        decimal.TryParse(Text(row, name), out var value) ? value : fallback;

    private static string Role(JsonElement player)
    {
        var role = Text(player, "role");
        if (role.Contains("Wicketkeeper", StringComparison.OrdinalIgnoreCase)) return "Wicketkeeper";
        if (role.Contains("all-rounder", StringComparison.OrdinalIgnoreCase)) return "All-rounder";
        if (role.Contains("Batter", StringComparison.OrdinalIgnoreCase)) return "Batter";
        return Text(player, "bowling_kind").Equals("spin", StringComparison.OrdinalIgnoreCase) ? "Spinner" : "Fast bowler";
    }

    private static int GameRating(JsonElement player, JsonElement? previousSeason)
    {
        if (previousSeason is null) return 70;
        var stats = previousSeason.Value;
        var runs = Number(stats, "runs");
        var wickets = Number(stats, "wickets");
        var matches = Math.Max(1, Number(stats, "matches", 1));
        var strikeRate = (double)Decimal(stats, "strike_rate");
        var economy = (double)Decimal(stats, "economy", 8);
        var rating = 58 + Math.Min(18, runs / 45) + Math.Min(14, wickets * 2)
            + (strikeRate >= 145 ? 5 : strikeRate >= 125 ? 3 : 0)
            + (economy > 0 && economy <= 7 ? 4 : economy > 10 ? -4 : 0)
            + Math.Min(4, matches / 4);
        return Math.Clamp(rating, 45, 96);
    }

    public static IplAuctionSeed? Build(
        string webRoot,
        IplAuctionSeasonProfile profile,
        IReadOnlyList<AuctionPlayer> sportmonksPlayers,
        IReadOnlyList<AuctionTeam> emptyTeams)
    {
        if (profile.Season < 2018) return null;
        var path = Path.Combine(webRoot, "data", "ipl-auction-history.json");
        if (!File.Exists(path)) return null;

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var playersById = root.GetProperty("players").EnumerateArray()
            .ToDictionary(x => Text(x, "player_id"), x => x.Clone());
        var seasonRows = root.GetProperty("seasons").EnumerateArray()
            .Where(x => Number(x, "season") == profile.Season).Select(x => x.Clone()).ToList();
        var previousRows = root.GetProperty("seasons").EnumerateArray()
            .Where(x => Number(x, "season") == profile.Season - 1)
            .GroupBy(x => Text(x, "player_id"))
            .ToDictionary(x => x.Key, x => x.First().Clone());
        var providerByName = sportmonksPlayers
            .GroupBy(x => Normalize(x.Name))
            .ToDictionary(x => x.Key, x => x.First());
        var playerCache = new Dictionary<string, AuctionPlayer>();

        AuctionPlayer MakePlayer(string id, decimal? officialBasePrice = null, string? rtmTeamId = null)
        {
            if (playerCache.TryGetValue(id, out var cached))
                return cached with { BasePrice = officialBasePrice ?? cached.BasePrice, RtmTeamId = rtmTeamId ?? cached.RtmTeamId };
            if (!playersById.TryGetValue(id, out var source))
                return new AuctionPlayer("ipl-" + id, "Unknown player", "Unknown", "Batter", officialBasePrice ?? 20m, "right", "", 70, null, int.TryParse(id, out var unknownId) ? unknownId : null);

            var name = Text(source, "name", "Unknown player");
            providerByName.TryGetValue(Normalize(name), out var provider);
            previousRows.TryGetValue(id, out var previous);
            var player = new AuctionPlayer(
                "ipl-" + id,
                name,
                Text(source, "country", "Unknown"),
                Role(source),
                officialBasePrice ?? 20m,
                Text(source, "batting_hand", "right"),
                Text(source, "bowling_style"),
                GameRating(source, previous.ValueKind == JsonValueKind.Undefined ? null : previous),
                provider?.ImagePath,
                provider?.ProviderId ?? (int.TryParse(id, out var parsed) ? parsed : null), rtmTeamId);
            playerCache[id] = player;
            return player;
        }

        var seededRows = seasonRows.Where(x => Text(x, "how") is "retained" or "carried" or "draft" or "traded").ToList();
        var retainedPlayers = new List<AuctionPlayer>();
        var seededByTeam = emptyTeams.ToDictionary(x => Normalize(x.Name), x => new List<AuctionPlayer>());
        foreach (var row in seededRows)
        {
            var id = Text(row, "player_id");
            if (!playersById.ContainsKey(id)) continue;
            var player = MakePlayer(id);
            var teamName = Normalize(Text(row, "team_name"));
            if (!seededByTeam.TryGetValue(teamName, out var squad)) continue;
            if (squad.All(x => x.Id != player.Id))
            {
                squad.Add(player);
                retainedPlayers.Add(player);
            }
        }

        var teams = emptyTeams.Select(team =>
        {
            var squad = seededByTeam[Normalize(team.Name)];
            var purse = profile.TeamPurseUnits.TryGetValue(team.Name, out var officialPurse) ? officialPurse : team.Purse;
            var retainedCount = seededRows.Count(x => Text(x, "how") == "retained" && Normalize(Text(x, "team_name")) == Normalize(team.Name));
            var rtmRemaining = profile.TeamRtmRemaining.TryGetValue(team.Name, out var officialRtm)
                ? officialRtm
                : profile.Season == 2018 ? Math.Clamp(profile.RetentionLimit - retainedCount, 0, profile.RtmLimit) : 0;
            return team with
            {
                Purse = purse,
                Squad = squad.Select(x => x.Id).ToList(),
                OverseasCount = squad.Count(x => x.Country != "India"),
                RtmRemaining = rtmRemaining
            };
        }).ToList();

        var rtmTeamsByPlayer = seasonRows.Where(x => Text(x, "how") == "rtm")
            .GroupBy(x => Text(x, "player_id"))
            .ToDictionary(x => x.Key, x => Text(x.First(), "team_name"));
        var bidRows = root.GetProperty("bids").EnumerateArray()
            .Where(x => Number(x, "season") == profile.Season)
            .GroupBy(x => Text(x, "player_id"))
            .ToList();
        var lots = new List<AuctionPlayer>();
        foreach (var group in bidRows)
        {
            var first = group.First();
            var id = Text(first, "player_id");
            if (!playersById.ContainsKey(id)) continue;
            decimal? basePrice = null;
            if (profile.Season == 2027)
            {
                var baseLakh = Decimal(first, "base_price_lakh");
                if (baseLakh > 0) basePrice = baseLakh;
            }
            var rtmTeamId = rtmTeamsByPlayer.TryGetValue(id, out var rtmTeamName) ? emptyTeams.FirstOrDefault(team => Normalize(team.Name) == Normalize(rtmTeamName))?.Id : null;
            lots.Add(MakePlayer(id, basePrice, rtmTeamId));
        }

        if (lots.Count < 1) return null;
        return new IplAuctionSeed(lots, retainedPlayers, teams);
    }
}
