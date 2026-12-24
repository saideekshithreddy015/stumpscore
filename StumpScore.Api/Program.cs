using System.Net;
using Npgsql;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("System.Net.Http.HttpClient.sportmonks", LogLevel.Warning);
builder.Logging.AddFilter("System.Net.Http.HttpClient.sportmonks-catalog", LogLevel.Warning);
if (builder.Environment.IsProduction()
    && (!IsPostgresConnection(Environment.GetEnvironmentVariable("DATABASE_URL"))
        || !IsPostgresConnection(Environment.GetEnvironmentVariable("AUCTION_DATABASE_URL"))))
{
    throw new InvalidOperationException("Production requires separate persistent PostgreSQL databases configured with DATABASE_URL and AUCTION_DATABASE_URL. SQLite is development/test only.");
}
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddDbContext<AuctionDb>(options =>
{
    var connection = Environment.GetEnvironmentVariable("AUCTION_DATABASE_URL");
    if (IsPostgresConnection(connection)) options.UseNpgsql(ToNpgsqlConnectionString(connection!));
    else options.UseSqlite(Environment.GetEnvironmentVariable("AUCTION_DB_PATH") ?? "/var/data/stumpscore-auction.db");
});
builder.Services.AddDbContext<StumpScoreDb>(options =>
{
    var connection = Environment.GetEnvironmentVariable("DATABASE_URL");
    var sqlitePath = Environment.GetEnvironmentVariable("STUMPSCORE_DB_PATH") ?? "/var/data/stumpscore.db";
    if (IsPostgresConnection(connection))
        options.UseNpgsql(ToNpgsqlConnectionString(connection!));
    else if (!string.IsNullOrWhiteSpace(connection) && connection.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))
        options.UseSqlite(connection);
    else
        options.UseSqlite($"Data Source={sqlitePath}");
});
builder.Services.AddHostedService<AuctionTickerService>();
builder.Services.AddHostedService<SportmonksStartupProbe>();
builder.Services.AddSignalR().AddJsonProtocol(options =>
{
    options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
});
builder.Services.AddHttpClient("groq", client =>
{
    client.BaseAddress = new Uri("https://api.groq.com/openai/v1/");
    client.Timeout = TimeSpan.FromSeconds(25);
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
});
builder.Services.AddHttpClient("sportmonks", client =>
{
    client.BaseAddress = new Uri("https://cricket.sportmonks.com/api/v2.0/");
    client.Timeout = TimeSpan.FromSeconds(15);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("StumpScore/2.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
});
builder.Services.AddHttpClient("fineleg", client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("StumpScore/2.0 (historical IPL auction archive; contact: support@stumpscore.app)");
    client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
});
builder.Services.AddHttpClient("sportmonks-catalog", client =>
{
    client.BaseAddress = new Uri("https://cricket.sportmonks.com/api/v2.0/");
    client.Timeout = TimeSpan.FromSeconds(45);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("StumpScore/2.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: GetRateLimitPartition(context),
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 300,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

static bool IsPostgresConnection(string? connection) =>
    !string.IsNullOrWhiteSpace(connection)
    && (connection.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
        || connection.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase)
        || connection.StartsWith("Host=", StringComparison.OrdinalIgnoreCase));

static string ToNpgsqlConnectionString(string connection)
{
    if (connection.StartsWith("Host=", StringComparison.OrdinalIgnoreCase)) return connection;
    var uri = new Uri(connection);
    var credentials = uri.UserInfo.Split(':', 2);
    var builder = new NpgsqlConnectionStringBuilder
    {
        Host = uri.Host,
        Port = uri.IsDefaultPort ? 5432 : uri.Port,
        Username = Uri.UnescapeDataString(credentials[0]),
        Password = credentials.Length > 1 ? Uri.UnescapeDataString(credentials[1]) : "",
        Database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/')),
        SslMode = SslMode.Require,
        Timeout = 15,
        CommandTimeout = 30
    };
    return builder.ConnectionString;
}

static string GetRateLimitPartition(HttpContext context)
{
    foreach (var header in new[] { "CF-Connecting-IP", "True-Client-IP" })
    {
        var candidate = context.Request.Headers[header].ToString();
        if (IPAddress.TryParse(candidate, out var address)) return address.ToString();
    }
    return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}

var app = builder.Build();
app.UseRateLimiter();
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
    var protectedAuctionMutation = HttpMethods.IsPost(context.Request.Method)
        && segments.Length >= 5
        && segments[0] == "api" && segments[1] == "auction" && segments[2] == "rooms"
        && segments[3].Length == 12
        && !segments[4].Equals("join", StringComparison.OrdinalIgnoreCase);
    if (!protectedAuctionMutation) { await next(); return; }

    var code = segments[3].ToUpperInvariant();
    var rawToken = context.Request.Headers.Authorization.ToString();
    if (rawToken.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) rawToken = rawToken[7..].Trim();
    if (string.IsNullOrWhiteSpace(rawToken)) rawToken = context.Request.Headers["X-Auction-Participant-Token"].ToString();
    if (string.IsNullOrWhiteSpace(rawToken))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { detail = "A room participant token is required." });
        return;
    }

    await using var scope = context.RequestServices.CreateAsyncScope();
    var auctionDb = scope.ServiceProvider.GetRequiredService<AuctionDb>();
    var tokenHash = AuctionAccessSecurity.Hash(rawToken);
    var access = await auctionDb.AccessTokens.AsNoTracking().SingleOrDefaultAsync(x =>
        x.RoomCode == code && x.TokenHash == tokenHash && x.RevokedAt == null, context.RequestAborted);
    if (access is null || access.CreatedAt < DateTimeOffset.UtcNow.AddDays(-30))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { detail = "The room participant token is invalid or expired." });
        return;
    }

    var room = await auctionDb.Rooms.AsNoTracking().SingleOrDefaultAsync(x => x.Code == code, context.RequestAborted);
    if (room is null)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new { detail = "Auction room not found." });
        return;
    }
    using var stateDocument = JsonDocument.Parse(room.StateJson);
    var participants = stateDocument.RootElement.GetProperty("participants").EnumerateArray()
        .Select(x => x.GetString() ?? "").ToArray();
    if (!participants.Contains(access.Participant, StringComparer.OrdinalIgnoreCase))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { detail = "This participant is no longer a member of the room." });
        return;
    }

    var action = segments[4].ToLowerInvariant();
    var hostOnly = action is "start" or "advance" or "skip" or "pause" or "resume" or "finish" or "ai-bid"
        || (action == "scout-report" && segments.Length > 5 && segments[5] == "ai");
    if (hostOnly && !access.IsHost)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        await context.Response.WriteAsJsonAsync(new { detail = "Only the room host can perform this action." });
        return;
    }
    if (hostOnly)
    {
        var suppliedHost = context.Request.Query["host"].ToString();
        if (!string.Equals(suppliedHost, access.Participant, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { detail = "Host identity must match the authenticated room token." });
            return;
        }
    }

    if (context.Request.ContentLength is > 0)
    {
        context.Request.EnableBuffering();
        using var body = await JsonDocument.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
        context.Request.Body.Position = 0;
        if (body.RootElement.ValueKind == JsonValueKind.Object)
        {
            var participantProperty = body.RootElement.EnumerateObject()
                .FirstOrDefault(property => property.Name.Equals("participant", StringComparison.OrdinalIgnoreCase));
            if (participantProperty.Value.ValueKind != JsonValueKind.Undefined
                && (participantProperty.Value.ValueKind != JsonValueKind.String
                    || !string.Equals(participantProperty.Value.GetString(), access.Participant, StringComparison.OrdinalIgnoreCase)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { detail = "Participant identity must match the authenticated room token." });
                return;
            }
        }
    }

    await next();
});
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<StumpScoreDb>();
    db.Database.EnsureCreated();
    if (db.Database.IsSqlite())
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS MatchAccessTokens (
                MatchId TEXT NOT NULL PRIMARY KEY,
                TokenHash TEXT NOT NULL,
                CreatedAt TEXT NOT NULL,
                RevokedAt TEXT NULL
            );
            """);
}
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseSwagger();
app.UseSwaggerUI();
app.MapGet("/api/health", async (StumpScoreDb matchesDb, AuctionDb auctionDb, ILogger<Program> logger, CancellationToken ct) =>
{
    var matchesDatabase = await matchesDb.Database.CanConnectAsync(ct);
    var auctionDatabase = await auctionDb.Database.CanConnectAsync(ct);
    logger.LogInformation("Health database connectivity: matches={MatchesDatabase}; auction={AuctionDatabase}.", matchesDatabase, auctionDatabase);
    var healthy = matchesDatabase && auctionDatabase;
    return Results.Json(new
    {
        status = healthy ? "ok" : "degraded",
        service = "stumpscore",
        runtime = ".NET 8",
        version = "2.0.0",
        databases = new
        {
            matches = matchesDatabase ? "connected" : "unavailable",
            auction = auctionDatabase ? "connected" : "unavailable"
        }
    }, statusCode: healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
});

app.MapGet("/api/global/status", () =>
{
    var configured = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SPORTMONKS_API_TOKEN"));
    return Results.Ok(new
    {
        provider = "Sportmonks Cricket API",
        configured,
        message = configured
            ? "Provider token is configured. Live coverage depends on the active Sportmonks subscription."
            : "Add SPORTMONKS_API_TOKEN to activate verified worldwide cricket data."
    });
});

app.MapGet("/api/global/live", async (IHttpClientFactory factory, CancellationToken cancellationToken) =>
    await Sportmonks.GetAsync(factory, "livescores?include=localteam,visitorteam,league,venue,runs,battings,bowlings,lineup", cancellationToken));

app.MapGet("/api/global/fixtures", async ([FromQuery(Name = "match_date")] DateOnly matchDate, IHttpClientFactory factory, CancellationToken cancellationToken) =>
{
    var day = matchDate.ToString("yyyy-MM-dd");
    var path = $"fixtures?filter[starts_between]={Uri.EscapeDataString(day + "," + day)}&include=localteam,visitorteam,league,venue,runs";
    return await Sportmonks.GetAsync(factory, path, cancellationToken);
});

app.MapGet("/api/matches", async (StumpScoreDb db, CancellationToken ct) =>
{
    var matches = await db.Matches.OrderByDescending(x => x.CreatedAt).ToListAsync(ct);
    return Results.Ok(matches.Select(MatchDto.From));
});

app.MapPost("/api/matches", async (CreateMatchRequest request, StumpScoreDb db, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(request.TeamA) || string.IsNullOrWhiteSpace(request.TeamB))
        return (IResult)Results.BadRequest(new { detail = "Both team names are required." });
    if (request.TeamA.Trim().Equals(request.TeamB.Trim(), StringComparison.OrdinalIgnoreCase))
        return (IResult)Results.UnprocessableEntity(new { detail = "Teams must have different names." });
    if (request.Overs is < 1 or > 50)
        return (IResult)Results.UnprocessableEntity(new { detail = "Overs must be between 1 and 50." });

    var state = new InningsState { TotalOvers = request.Overs };
    var match = new CricketMatch
    {
        Id = Guid.NewGuid().ToString("N"),
        Title = $"{request.TeamA.Trim()} vs {request.TeamB.Trim()}",
        TeamA = request.TeamA.Trim(),
        TeamB = request.TeamB.Trim(),
        Venue = string.IsNullOrWhiteSpace(request.Venue) ? "Local ground" : request.Venue.Trim(),
        Overs = request.Overs,
        Status = "live",
        ScoreJson = JsonSerializer.Serialize(state.Snapshot(), ScoreJson.Options),
        CreatedAt = DateTimeOffset.UtcNow
    };
    var scoringToken = AuctionAccessSecurity.CreateToken();
    db.Matches.Add(match);
    db.MatchAccessTokens.Add(new MatchAccessToken
    {
        MatchId = match.Id,
        TokenHash = AuctionAccessSecurity.Hash(scoringToken),
        CreatedAt = DateTimeOffset.UtcNow
    });
    await db.SaveChangesAsync(ct);
    return Results.Created($"/api/matches/{match.Id}", new { match = MatchDto.From(match), scoring_token = scoringToken });
});

app.MapGet("/api/matches/{matchId}", async (string matchId, StumpScoreDb db, CancellationToken ct) =>
{
    var match = await db.Matches.FindAsync([matchId], ct);
    return match is null ? (IResult)Results.NotFound(new { detail = "Match not found." }) : Results.Ok(MatchDto.From(match));
});

app.MapPost("/api/matches/{matchId}/deliveries", async (
    string matchId, DeliveryRequest request, HttpContext context, StumpScoreDb db, IHubContext<MatchHub> hub, CancellationToken ct) =>
{
    var scoringToken = context.Request.Headers["X-Scoring-Token"].ToString();
    if (string.IsNullOrWhiteSpace(scoringToken))
        return Results.Unauthorized();
    var access = await db.MatchAccessTokens.AsNoTracking().SingleOrDefaultAsync(x =>
        x.MatchId == matchId && x.TokenHash == AuctionAccessSecurity.Hash(scoringToken)
        && x.RevokedAt == null, ct);
    if (access is null || access.CreatedAt < DateTimeOffset.UtcNow.AddDays(-30))
        return Results.Unauthorized();

    var match = await db.Matches.FindAsync([matchId], ct);
    if (match is null) return Results.NotFound(new { detail = "Match not found." });

    InningsState state;
    try
    {
        state = JsonSerializer.Deserialize<InningsState>(match.ScoreJson, ScoreJson.Options) ?? new InningsState { TotalOvers = match.Overs };
        state.TotalOvers = match.Overs;
        state.Apply(request.Runs, request.Extra ?? "none", request.Wicket);
    }
    catch (InvalidOperationException ex)
    {
        return (IResult)Results.Conflict(new { detail = ex.Message });
    }
    catch (ArgumentException ex)
    {
        return (IResult)Results.UnprocessableEntity(new { detail = ex.Message });
    }

    match.ScoreJson = JsonSerializer.Serialize(state.Snapshot());
    match.Status = state.Status;
    await db.SaveChangesAsync(ct);
    var dto = MatchDto.From(match);
    await hub.Clients.Group(matchId).SendAsync("ScoreUpdated", dto, ct);
    return Results.Ok(dto);
});

app.MapHub<MatchHub>("/hubs/matches");
AuctionModule.Map(app);
IplAuctionArchiveModule.Map(app);
app.MapFallbackToFile("index.html");
app.Run();

public sealed class StumpScoreDb(DbContextOptions<StumpScoreDb> options) : DbContext(options)
{
    public DbSet<CricketMatch> Matches => Set<CricketMatch>();
    public DbSet<MatchAccessToken> MatchAccessTokens => Set<MatchAccessToken>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CricketMatch>().HasKey(x => x.Id);
        modelBuilder.Entity<CricketMatch>().Property(x => x.ScoreJson).HasDefaultValue("{}");
        modelBuilder.Entity<MatchAccessToken>().ToTable("MatchAccessTokens");
        modelBuilder.Entity<MatchAccessToken>().HasKey(x => x.MatchId);
    }
}

public sealed class MatchAccessToken
{
    public string MatchId { get; set; } = "";
    public string TokenHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class CricketMatch
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string TeamA { get; set; } = "";
    public string TeamB { get; set; } = "";
    public string Venue { get; set; } = "Local ground";
    public int Overs { get; set; } = 20;
    public string Status { get; set; } = "upcoming";
    public string ScoreJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed record CreateMatchRequest(string TeamA, string TeamB, string? Venue, int Overs = 20);
public sealed record DeliveryRequest(int Runs = 0, string? Extra = "none", bool Wicket = false);

public sealed record MatchDto(string Id, string Title, string TeamA, string TeamB, string Venue,
    int Overs, string Status, JsonElement Score, DateTimeOffset CreatedAt)
{
    public static MatchDto From(CricketMatch match) => new(
        match.Id, match.Title, match.TeamA, match.TeamB, match.Venue, match.Overs, match.Status,
        JsonDocument.Parse(string.IsNullOrWhiteSpace(match.ScoreJson) ? "{}" : match.ScoreJson).RootElement.Clone(),
        match.CreatedAt);
}

public sealed class InningsState
{
    public int Runs { get; set; }
    public int Wickets { get; set; }
    public int LegalBalls { get; set; }
    public int TotalOvers { get; set; } = 20;
    public string Striker { get; set; } = "Batter 1";
    public string NonStriker { get; set; } = "Batter 2";
    public string Bowler { get; set; } = "Bowler 1";
    public string Status { get; set; } = "live";

    public object Snapshot() => new
    {
        runs = Runs, wickets = Wickets, legal_balls = LegalBalls, total_overs = TotalOvers,
        striker = Striker, non_striker = NonStriker, bowler = Bowler, status = Status,
        overs = $"{LegalBalls / 6}.{LegalBalls % 6}",
        run_rate = LegalBalls == 0 ? 0 : Math.Round(Runs / (LegalBalls / 6d), 2)
    };

    public void Apply(int runs, string extra, bool wicket)
    {
        if (Status != "live") throw new InvalidOperationException("This innings is not live.");
        if (Wickets >= 10) throw new InvalidOperationException("All out.");
        if (LegalBalls >= TotalOvers * 6) throw new InvalidOperationException("Overs limit reached.");
        if (runs is < 0 or > 6) throw new ArgumentException("Runs must be between 0 and 6.");
        if (extra is not ("none" or "wide" or "no_ball" or "bye" or "leg_bye"))
            throw new ArgumentException("Unsupported extra type.");

        var legal = true;
        switch (extra)
        {
            case "wide":
                Runs += 1 + runs; legal = false;
                if (runs % 2 == 1) SwapStrike();
                break;
            case "no_ball":
                Runs += 1 + runs; legal = false;
                if (runs % 2 == 1) SwapStrike();
                break;
            case "bye":
            case "leg_bye":
                Runs += runs;
                if (runs % 2 == 1) SwapStrike();
                break;
            default:
                Runs += runs;
                if (runs % 2 == 1) SwapStrike();
                break;
        }
        if (wicket) Wickets++;
        if (legal)
        {
            LegalBalls++;
            if (LegalBalls % 6 == 0) SwapStrike();
        }
        if (Wickets >= 10 || LegalBalls >= TotalOvers * 6) Status = "completed";
    }

    private void SwapStrike() => (Striker, NonStriker) = (NonStriker, Striker);
}

public sealed class MatchHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var matchId = Context.GetHttpContext()?.Request.Query["matchId"].ToString();
        if (!string.IsNullOrWhiteSpace(matchId)) await Groups.AddToGroupAsync(Context.ConnectionId, matchId);
        await base.OnConnectedAsync();
    }
}

public static class ScoreJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true
    };
}

public sealed class SportmonksStartupProbe(
    IHttpClientFactory factory,
    ILogger<SportmonksStartupProbe> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var token = Environment.GetEnvironmentVariable("SPORTMONKS_API_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
        {
            logger.LogWarning("Sportmonks startup probe skipped: provider token is not configured.");
            return;
        }

        try
        {
            var client = factory.CreateClient("sportmonks");
            var path = "livescores?api_token=" + Uri.EscapeDataString(token);
            using var response = await client.GetAsync(path, stoppingToken);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                logger.LogError("Sportmonks startup probe failed: provider rejected the configured token or subscription (HTTP {StatusCode}).", (int)response.StatusCode);
                return;
            }
            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("Sportmonks startup probe failed with HTTP {StatusCode}.", (int)response.StatusCode);
                return;
            }

            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(stoppingToken));
            var count = document.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                ? data.GetArrayLength() : 0;
            var day = DateTime.UtcNow.ToString("yyyy-MM-dd");
            var endDay = DateTime.UtcNow.AddDays(7).ToString("yyyy-MM-dd");
            var fixturePath = "fixtures?filter[starts_between]=" + Uri.EscapeDataString(day + "," + endDay)
                + "&api_token=" + Uri.EscapeDataString(token);
            using var fixtureResponse = await client.GetAsync(fixturePath, stoppingToken);
            var fixtureCount = 0;
            if (fixtureResponse.IsSuccessStatusCode)
            {
                using var fixtureDocument = JsonDocument.Parse(await fixtureResponse.Content.ReadAsStringAsync(stoppingToken));
                fixtureCount = fixtureDocument.RootElement.TryGetProperty("data", out var fixtures)
                    && fixtures.ValueKind == JsonValueKind.Array ? fixtures.GetArrayLength() : 0;
            }
            var playerCatalog = await AuctionPlayerCatalog.GetAsync(factory, stoppingToken);
            logger.LogInformation("Sportmonks real-player catalogue probe completed. Real players loaded: {PlayerCount}. Catalogue status: {CatalogueStatus}.", playerCatalog.Players.Count, playerCatalog.Players.Count > 0 ? "available" : playerCatalog.Error ?? "unavailable");
            logger.LogInformation(
                "Sportmonks startup probe succeeded. Provider reachable; live matches returned: {LiveMatchCount}; fixtures in the next 7 days ({FromDate} to {ToDate}): {FixtureCount}.",
                count, day, endDay, fixtureCount);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError("Sportmonks startup probe timed out.");
        }
        catch (HttpRequestException ex)
        {
            logger.LogError(ex, "Sportmonks startup probe could not reach the provider.");
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Sportmonks startup probe received invalid JSON.");
        }
    }
}

public static class Sportmonks
{
    public static async Task<IResult> GetAsync(IHttpClientFactory factory, string path, CancellationToken ct)
    {
        var token = Environment.GetEnvironmentVariable("SPORTMONKS_API_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
            return Results.Ok(new { configured = false, provider = "Sportmonks Cricket API", data = Array.Empty<object>() });

        var client = factory.CreateClient("sportmonks");
        var separator = path.Contains('?') ? "&" : "?";
        var url = path + separator + "api_token=" + Uri.EscapeDataString(token);
        try
        {
            using var response = await client.GetAsync(url, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return Results.Problem("The cricket data provider rejected the configured token or subscription.", statusCode: 502);
            if (!response.IsSuccessStatusCode)
                return Results.Problem($"Cricket data provider returned HTTP {(int)response.StatusCode}.", statusCode: 502);
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var data = document.RootElement.TryGetProperty("data", out var payload) ? payload.Clone() : JsonDocument.Parse("[]").RootElement.Clone();
            var pagination = document.RootElement.TryGetProperty("meta", out var meta) && meta.TryGetProperty("pagination", out var page)
                ? page.Clone() : (JsonElement?)null;
            return Results.Ok(new { configured = true, provider = "Sportmonks Cricket API", data, pagination });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Results.Problem("The cricket data provider timed out. Please try again.", statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("Worldwide cricket data is temporarily unavailable.", statusCode: 502);
        }
        catch (JsonException)
        {
            return Results.Problem("The cricket data provider returned an invalid response.", statusCode: 502);
        }
    }
}

public partial class Program { }
