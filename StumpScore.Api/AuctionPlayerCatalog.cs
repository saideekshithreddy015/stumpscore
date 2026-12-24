using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

public sealed record AuctionPlayerCatalogResult(IReadOnlyList<AuctionPlayer> Players, string Source, string? Error = null);

public static class AuctionPlayerCatalog
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static IReadOnlyList<AuctionPlayer> Cached = Array.Empty<AuctionPlayer>();
    private static DateTimeOffset ExpiresAt = DateTimeOffset.MinValue;
    private static string? LastError;
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(6);

    public static async Task<AuctionPlayerCatalogResult> GetAsync(IHttpClientFactory factory, CancellationToken ct)
    {
        if (Cached.Count > 0 && ExpiresAt > DateTimeOffset.UtcNow)
            return new(Cached, "Sportmonks Cricket API · real player records · refreshed every 6 hours");
        await Gate.WaitAsync(ct);
        try
        {
            if (Cached.Count > 0 && ExpiresAt > DateTimeOffset.UtcNow)
                return new(Cached, "Sportmonks Cricket API · real player records · refreshed every 6 hours");
            var token = Environment.GetEnvironmentVariable("SPORTMONKS_API_TOKEN");
            if (string.IsNullOrWhiteSpace(token))
                return new(Array.Empty<AuctionPlayer>(), "Sportmonks Cricket API", "SPORTMONKS_API_TOKEN is not configured. Real players cannot be loaded.");

            var client = factory.CreateClient("sportmonks-catalog");
            using var playersResponse = await client.GetAsync("players?api_token=" + Uri.EscapeDataString(token), ct);
            if (playersResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new(Array.Empty<AuctionPlayer>(), "Sportmonks Cricket API", "Sportmonks rejected the configured token or the current subscription does not include the player catalogue.");
            if (!playersResponse.IsSuccessStatusCode)
                return new(Array.Empty<AuctionPlayer>(), "Sportmonks Cricket API", $"Sportmonks player catalogue returned HTTP {(int)playersResponse.StatusCode}.");
            using var playersDoc = JsonDocument.Parse(await playersResponse.Content.ReadAsStringAsync(ct));
            if (!playersDoc.RootElement.TryGetProperty("data", out var playersData) || playersData.ValueKind != JsonValueKind.Array)
                return new(Array.Empty<AuctionPlayer>(), "Sportmonks Cricket API", "Sportmonks returned no player data.");

            using var countriesResponse = await client.GetAsync("countries?api_token=" + Uri.EscapeDataString(token), ct);
            if (!countriesResponse.IsSuccessStatusCode)
                return new(Array.Empty<AuctionPlayer>(), "Sportmonks Cricket API", "The country lookup could not be loaded, so player nationalities cannot be verified.");
            using var countriesDoc = JsonDocument.Parse(await countriesResponse.Content.ReadAsStringAsync(ct));
            var countries = new Dictionary<int, string>();
            if (countriesDoc.RootElement.TryGetProperty("data", out var countryData) && countryData.ValueKind == JsonValueKind.Array)
            {
                foreach (var country in countryData.EnumerateArray())
                {
                    if (country.TryGetProperty("id", out var id) && id.TryGetInt32(out var countryId)
                        && country.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String)
                        countries[countryId] = name.GetString() ?? "";
                }
            }

            var mapped = new List<AuctionPlayer>();
            var seenIds = new HashSet<int>();
            foreach (var item in playersData.EnumerateArray())
            {
                if (!item.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var providerId) || !seenIds.Add(providerId))
                    continue;
                var name = ReadString(item, "fullname");
                if (string.IsNullOrWhiteSpace(name))
                    name = string.Join(" ", new[] { ReadString(item, "firstname"), ReadString(item, "lastname") }.Where(x => !string.IsNullOrWhiteSpace(x)));
                if (!IsRealProviderName(name)) continue;
                var countryId = item.TryGetProperty("country_id", out var countryElement) && countryElement.TryGetInt32(out var parsedCountry) ? parsedCountry : -1;
                if (!countries.TryGetValue(countryId, out var countryName) || string.IsNullOrWhiteSpace(countryName)) continue;
                var batting = NormalizeBatting(ReadString(item, "battingstyle"));
                var bowling = NormalizeBowling(ReadString(item, "bowlingstyle"));
                var position = item.TryGetProperty("position", out var positionElement) && positionElement.ValueKind == JsonValueKind.Object
                    ? ReadString(positionElement, "name") : "";
                var role = NormalizeRole(position, bowling);
                var image = ReadString(item, "image_path");
                if (!Uri.TryCreate(image, UriKind.Absolute, out var imageUri) || imageUri.Scheme != Uri.UriSchemeHttps)
                    image = "";
                var rating = role switch { "All-rounder" => 78, "Wicketkeeper" => 76, "Fast bowler" => 75, "Spinner" => 75, _ => 74 };
                // Base price and rating are explicit game mechanics, not official player valuations or performance statistics.
                mapped.Add(new AuctionPlayer("sm-" + providerId, name.Trim(), countryName, role, 100m,
                    batting, bowling, rating, string.IsNullOrWhiteSpace(image) ? null : image, providerId));
            }
            if (mapped.Count == 0)
                return new(Array.Empty<AuctionPlayer>(), "Sportmonks Cricket API", "The provider returned no player records with verified country data.");
            Cached = mapped.OrderBy(p => p.Name).ToArray();
            ExpiresAt = DateTimeOffset.UtcNow.Add(CacheDuration);
            LastError = null;
            return new(Cached, "Sportmonks Cricket API · real player records · game-only base prices and scout ratings · refreshed every 6 hours");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { LastError = "Sportmonks player catalogue request timed out."; }
        catch (HttpRequestException) { LastError = "Sportmonks player catalogue is temporarily unreachable."; }
        catch (JsonException) { LastError = "Sportmonks returned an invalid player or country response."; }
        finally { Gate.Release(); }
        return Cached.Count > 0
            ? new(Cached, "Sportmonks Cricket API · cached real player records · game-only valuations", LastError)
            : new(Array.Empty<AuctionPlayer>(), "Sportmonks Cricket API", LastError ?? "Real-player catalogue unavailable.");
    }

    private static bool IsRealProviderName(string value)
    {
        var name = string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length < 3 || !name.Any(char.IsLetter)) return false;
        var normalized = name.Trim().ToLowerInvariant();
        if (normalized is "unknown" or "unknown player" or "n/a" or "na" or "test" or "test player" or "dummy" or "dummy player" or "sample" or "sample player" or "fictional" or "fictional player" or "player") return false;
        if (System.Text.RegularExpressions.Regex.IsMatch(normalized, @"^(player|test|dummy|sample|unknown)\s*#?\d+$")) return false;
        return true;
    }

    private static string ReadString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static string NormalizeBatting(string value) =>
        value.Contains("left", StringComparison.OrdinalIgnoreCase) ? "Left-hand" :
        value.Contains("right", StringComparison.OrdinalIgnoreCase) ? "Right-hand" : "Not listed";

    private static string NormalizeBowling(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "Not listed";
        return value.Replace('-', ' ').Replace('_', ' ').Trim();
    }

    private static string NormalizeRole(string position, string bowling)
    {
        var p = position.ToLowerInvariant();
        if (p.Contains("keeper")) return "Wicketkeeper";
        if (p.Contains("all") || p.Contains("round")) return "All-rounder";
        if (p.Contains("bowl") && (bowling.Contains("spin", StringComparison.OrdinalIgnoreCase)
            || bowling.Contains("break", StringComparison.OrdinalIgnoreCase)
            || bowling.Contains("orthodox", StringComparison.OrdinalIgnoreCase)
            || bowling.Contains("wrist", StringComparison.OrdinalIgnoreCase))) return "Spinner";
        if (p.Contains("bowl")) return "Fast bowler";
        if (p.Contains("bat")) return "Batter";
        if (bowling.Contains("spin", StringComparison.OrdinalIgnoreCase)
            || bowling.Contains("break", StringComparison.OrdinalIgnoreCase)
            || bowling.Contains("orthodox", StringComparison.OrdinalIgnoreCase)
            || bowling.Contains("wrist", StringComparison.OrdinalIgnoreCase)) return "Spinner";
        return "Batter";
    }
}
