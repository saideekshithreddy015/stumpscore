using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;

public sealed record IplHistoricalSale(string Player, string Franchise, string BasePrice, string SoldPrice, decimal? BaseUnits, decimal? SoldUnits, string SourceUrl);

public static class IplAuctionArchiveModule
{
    private static readonly ConcurrentDictionary<int, (DateTimeOffset At, IReadOnlyList<IplHistoricalSale> Rows)> Cache = new();
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/auction/ipl/history/{season:int}/sales", async (int season, IHttpClientFactory factory, CancellationToken ct) =>
        {
            if (season is < 2008 or > 2017)
                return Results.BadRequest(new { detail = "This endpoint serves the 2008–2017 historical archive only." });

            var sourceUrl = $"https://fineleg.app/almanack/auctions/{season}";
            if (Cache.TryGetValue(season, out var cached) && DateTimeOffset.UtcNow - cached.At < CacheTtl)
                return Results.Ok(new { season, source = "Fine Leg XI (unofficial archive)", source_url = sourceUrl, available = true, cached = true, sales = cached.Rows });

            try
            {
                var client = factory.CreateClient("fineleg");
                using var response = await client.GetAsync(sourceUrl, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                var html = await response.Content.ReadAsStringAsync(ct);
                var rows = ParseSales(html, season, sourceUrl);
                if (rows.Count == 0)
                    return Results.Ok(new { season, source = "Fine Leg XI (unofficial archive)", source_url = sourceUrl, available = false, note = "The source page was reachable, but its sale table could not be parsed. No records were fabricated.", sales = Array.Empty<IplHistoricalSale>() });

                Cache[season] = (DateTimeOffset.UtcNow, rows);
                return Results.Ok(new { season, source = "Fine Leg XI (unofficial archive)", source_url = sourceUrl, available = true, cached = false, sales = rows });
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Results.Problem("The historical archive request timed out. Retry later or use the source archive link.", statusCode: StatusCodes.Status504GatewayTimeout);
            }
            catch (HttpRequestException)
            {
                return Results.Problem("The external historical archive is temporarily unavailable. No records were fabricated.", statusCode: StatusCodes.Status502BadGateway);
            }
        });
    }

    private static IReadOnlyList<IplHistoricalSale> ParseSales(string html, int season, string sourceUrl)
    {
        foreach (Match table in Regex.Matches(html, @"<table\\b[^>]*>(.*?)</table>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
        {
            var body = table.Groups[1].Value;
            var headerMatch = Regex.Match(body, @"<tr\\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            var header = CellTexts(headerMatch.Groups[1].Value);
            if (header.Count < 4 || !header.Any(x => x.Equals("Player", StringComparison.OrdinalIgnoreCase))
                || !header.Any(x => x.Contains("Bought by", StringComparison.OrdinalIgnoreCase))
                || !header.Any(x => x.Equals("Base", StringComparison.OrdinalIgnoreCase))
                || !header.Any(x => x.Equals("Price", StringComparison.OrdinalIgnoreCase)))
                continue;

            var playerIndex = header.FindIndex(x => x.Equals("Player", StringComparison.OrdinalIgnoreCase));
            var teamIndex = header.FindIndex(x => x.Contains("Bought by", StringComparison.OrdinalIgnoreCase));
            var baseIndex = header.FindIndex(x => x.Equals("Base", StringComparison.OrdinalIgnoreCase));
            var priceIndex = header.FindIndex(x => x.Equals("Price", StringComparison.OrdinalIgnoreCase));
            var output = new List<IplHistoricalSale>();
            foreach (Match row in Regex.Matches(body, @"<tr\\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline).Skip(1))
            {
                var cells = CellTexts(row.Groups[1].Value);
                if (cells.Count <= Math.Max(Math.Max(playerIndex, teamIndex), Math.Max(baseIndex, priceIndex))) continue;
                var player = cells[playerIndex];
                var team = cells[teamIndex];
                var basePrice = cells[baseIndex];
                var soldPrice = cells[priceIndex];
                if (string.IsNullOrWhiteSpace(player) || string.IsNullOrWhiteSpace(team) || string.IsNullOrWhiteSpace(soldPrice)) continue;
                if (player.Equals("Player", StringComparison.OrdinalIgnoreCase)) continue;
                output.Add(new IplHistoricalSale(player, team, basePrice, soldPrice,
                    ParseMoney(basePrice, season), ParseMoney(soldPrice, season), sourceUrl));
            }
            if (output.Count > 0) return output;
        }
        return [];
    }

    private static List<string> CellTexts(string row)
    {
        return Regex.Matches(row, @"<t[dh]\\b[^>]*>(.*?)</t[dh]>", RegexOptions.IgnoreCase | RegexOptions.Singleline)
            .Select(match => Regex.Replace(match.Groups[1].Value, "<[^>]+>", " "))
            .Select(WebUtility.HtmlDecode)
            .Select(value => Regex.Replace(value, @"\\s+", " ").Trim())
            .ToList();
    }

    private static decimal? ParseMoney(string value, int season)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() is "—" or "-") return null;
        var match = Regex.Match(value.Replace(",", ""), @"(?<number>\\d+(?:\\.\\d+)?)\\s*(?<unit>million|m|thousand|k|cr|crore|lakh)?", RegexOptions.IgnoreCase);
        if (!match.Success || !decimal.TryParse(match.Groups["number"].Value, System.Globalization.NumberStyles.Number,
            System.Globalization.CultureInfo.InvariantCulture, out var number)) return null;
        var unit = match.Groups["unit"].Value.ToLowerInvariant();
        var isUsd = season <= 2013;
        if (isUsd)
            return unit is "m" or "million" ? number * 1000m : unit is "k" or "thousand" ? number : number / 1000m;
        return unit is "cr" or "crore" ? number * 100m : unit == "lakh" ? number : number;
    }
}
