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
        var bowling = Text(player, "bowling_kind") + " " + Text(player, "bowling_style");
        return new[] { "spin", "legbreak", "leg break", "offbreak", "off break", "orthodox", "chinaman", "googly", "wrist" }
            .Any(term => bowling.Contains(term, StringComparison.OrdinalIgnoreCase)) ? "Spinner" : "Fast bowler";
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

    // Only a complete, explicitly verified season snapshot can seed a historical auction.
    // Sold-player ledgers and modern player catalogues are not eligibility lists.
    public static IplAuctionSeed? Build(
        string webRoot,
        IplAuctionSeasonProfile profile,
        IReadOnlyList<AuctionPlayer> realPlayerCatalogue,
        IReadOnlyList<AuctionTeam> emptyTeams)
    {
        var path = Path.Combine(webRoot, "data", "ipl-auction-history.json");
        if (!File.Exists(path)) return null;

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        if (!root.TryGetProperty("auction_pools", out var pools) || pools.ValueKind != JsonValueKind.Array)
            return null;

        var snapshot = pools.EnumerateArray().FirstOrDefault(row => Number(row, "season") == profile.Season);
        if (snapshot.ValueKind != JsonValueKind.Object ||
            !bool.TryParse(Text(snapshot, "verified"), out var verified) || !verified ||
            !Text(snapshot, "completeness").Equals("complete", StringComparison.OrdinalIgnoreCase))
            return null;

        if (!snapshot.TryGetProperty("entrants", out var entrants) || entrants.ValueKind != JsonValueKind.Array ||
            !snapshot.TryGetProperty("retained", out var retainedRows) || retainedRows.ValueKind != JsonValueKind.Array)
            return null;

        var playersById = root.GetProperty("players").EnumerateArray()
            .ToDictionary(row => Text(row, "player_id"), row => row.Clone());
        var providerByName = realPlayerCatalogue
            .GroupBy(player => Normalize(player.Name))
            .ToDictionary(group => group.Key, group => group.First());
        var previousRows = root.GetProperty("seasons").EnumerateArray()
            .Where(row => Number(row, "season") == profile.Season - 1)
            .GroupBy(row => Text(row, "player_id"))
            .ToDictionary(group => group.Key, group => group.First().Clone());
        var cache = new Dictionary<string, AuctionPlayer>();

        AuctionPlayer? MakePlayer(JsonElement row)
        {
            // Historical snapshots may embed their own identity fields (especially pre-2018).
            // player_id is optional; the season-local player_key is preferred for stable identity.
            var id = Text(row, "player_key", Text(row, "player_id"));
            JsonElement source = default;
            var hasMaster = !string.IsNullOrWhiteSpace(id) && playersById.TryGetValue(id, out source);
            if (!hasMaster) source = row;

            var name = Text(row, "name", Text(source, "name"));
            var country = Text(row, "country", Text(source, "country"));
            var roleText = Text(row, "role", Text(source, "role"));
            var basePrice = Decimal(row, "base_price_units", -1m);
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(country) ||
                string.IsNullOrWhiteSpace(roleText) || basePrice <= 0)
                return null;

            if (string.IsNullOrWhiteSpace(id)) id = Normalize(name);
            var stableId = "ipl-" + profile.Season + "-" + id;
            if (cache.TryGetValue(stableId, out var cached))
                return cached with { BasePrice = basePrice };

            providerByName.TryGetValue(Normalize(name), out var provider);
            previousRows.TryGetValue(Text(row, "player_id"), out var previous);
            var role = !string.IsNullOrWhiteSpace(Text(row, "role")) ? Role(row) : Role(source);
            var player = new AuctionPlayer(stableId, name, country,
                role, basePrice, Text(row, "batting_hand", Text(source, "batting_hand", "right")),
                Text(row, "bowling_style", Text(source, "bowling_style")),
                GameRating(source, previous.ValueKind == JsonValueKind.Undefined ? null : previous),
                provider?.ImagePath, provider?.ProviderId);
            cache[stableId] = player;
            return player;
        }

        var lots = entrants.EnumerateArray().Select(MakePlayer).ToList();
        if (lots.Count == 0 || lots.Any(player => player is null) ||
            lots.Select(player => player!.Id).Distinct(StringComparer.Ordinal).Count() != lots.Count)
            return null;

        var teamsByName = emptyTeams.ToDictionary(team => Normalize(team.Name), team => team);
        var squadByTeam = emptyTeams.ToDictionary(team => team.Id, _ => new List<AuctionPlayer>());
        var retainedPlayers = new List<AuctionPlayer>();
        foreach (var row in retainedRows.EnumerateArray())
        {
            var player = MakePlayer(row);
            var teamName = Normalize(Text(row, "team_name"));
            if (player is null || !teamsByName.TryGetValue(teamName, out var team) ||
                squadByTeam[team.Id].Any(existing => existing.Id == player.Id))
                return null;
            squadByTeam[team.Id].Add(player);
            retainedPlayers.Add(player);
        }

        var teams = emptyTeams.Select(team =>
        {
            var squad = squadByTeam[team.Id];
            var purse = profile.TeamPurseUnits.TryGetValue(team.Name, out var amount) ? amount : team.Purse;
            var rtm = profile.TeamRtmRemaining.TryGetValue(team.Name, out var rights) ? rights : 0;
            return team with
            {
                Purse = purse,
                Squad = squad.Select(player => player.Id).ToList(),
                OverseasCount = squad.Count(player => !player.Country.Equals("India", StringComparison.OrdinalIgnoreCase)),
                RtmRemaining = rtm
            };
        }).ToList();

        if (lots.Any(lot => retainedPlayers.Any(retained => retained.Id == lot!.Id))) return null;
        return new IplAuctionSeed(lots.Select(player => player!).ToList(), retainedPlayers, teams);
    }
}
