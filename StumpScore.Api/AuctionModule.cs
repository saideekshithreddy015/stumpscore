using System.Collections.Concurrent;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

public sealed class AuctionDb(DbContextOptions<AuctionDb> options) : DbContext(options)
{
    public DbSet<AuctionRoom> Rooms => Set<AuctionRoom>();
    public DbSet<AuctionAccessToken> AccessTokens => Set<AuctionAccessToken>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuctionRoom>().HasKey(x => x.Code);
        modelBuilder.Entity<AuctionRoom>().HasIndex(x => x.CreatedAt);
        modelBuilder.Entity<AuctionAccessToken>().ToTable("AuctionAccessTokens");
        modelBuilder.Entity<AuctionAccessToken>().HasKey(x => x.Id);
        modelBuilder.Entity<AuctionAccessToken>().HasIndex(x => new { x.RoomCode, x.TokenHash }).IsUnique();
    }
}

public sealed class AuctionRoom
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Host { get; set; } = "";
    public string Mode { get; set; } = "multiplayer";
    public string Status { get; set; } = "lobby";
    public string StateJson { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AuctionAccessToken
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string RoomCode { get; set; } = "";
    public string Participant { get; set; } = "";
    public bool IsHost { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public static class AuctionAccessSecurity
{
    public static string CreateToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
        .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}

public sealed record AuctionCreateRequest(string Name, string Host, string Mode = "multiplayer", int TeamCount = 10, decimal Purse = 12000, int SquadLimit = 25, int OverseasLimit = 8, int BidTimerSeconds = 20, string Format = "mega", bool IsPublic = true, bool AutoFillBots = true, int? IplSeason = null, string? Franchise = null);
public sealed record AuctionJoinRequest(string Participant, string TeamId);
public sealed record AuctionBidRequest(string Participant, decimal Amount);
public sealed record AuctionRtmRequest(string Participant);
public sealed record AuctionPlayer(string Id, string Name, string Country, string Role, decimal BasePrice, string BattingStyle, string BowlingStyle, int Rating, string? ImagePath = null, int? ProviderId = null, string? RtmTeamId = null);
public sealed record AuctionTeam(string Id, string Name, string ShortName, string Owner, decimal Purse, List<string> Squad, int OverseasCount)
{
    public int RtmRemaining { get; init; }
    public string AiStyle { get; init; } = "balanced";
}
public sealed record AuctionBid(string TeamId, string TeamName, string Participant, decimal Amount, DateTimeOffset At)
{
    public string? PlayerId { get; init; }
}
public sealed record AuctionState(
    int Version, string Code, string Name, string Mode, string Status, int TeamCount,
    decimal StartingPurse, int SquadLimit, int OverseasLimit, int BidTimerSeconds,
    int CurrentPlayerIndex, DateTimeOffset? BidDeadline, decimal CurrentBid,
    string? HighestBidTeamId, List<AuctionTeam> Teams, List<AuctionPlayer> Players,
    List<AuctionBid> BidHistory, List<string> SoldPlayerIds, List<string> UnsoldPlayerIds,
    List<string> Participants, string? LastResult, string? ChampionTeamId)
{
    public string Format { get; init; } = "mega";
    public int? IplSeason { get; init; }
    public string Currency { get; init; } = "INR";
    public string IplAuctionType { get; init; } = "custom";
    public int AuctionLotCount { get; init; }
    public int MinimumSquad { get; init; } = 11;
    public string? HistoricalRosterNote { get; init; }
    public bool RtmWindowOpen { get; init; }
    public DateTimeOffset? RtmDeadline { get; init; }
    public bool IsPublic { get; init; } = true;
    public bool AutoFillBots { get; init; } = true;
    public bool IsPaused { get; init; }
    public DateTimeOffset? PausedAt { get; init; }
    public DateTimeOffset? NextAiActionAt { get; init; }
    public List<AuctionMessage> Messages { get; init; } = [];
    public List<AuctionActivity> Activity { get; init; } = [];
    public List<AuctionTrade> Trades { get; init; } = [];
    public Dictionary<string, List<string>> PassVotes { get; init; } = new();
}
public sealed record AuctionMessage(string Id, string Participant, string Text, DateTimeOffset At);
public sealed record AuctionActivity(string Id, string Type, string Actor, string Summary, DateTimeOffset At);
public sealed record AuctionTrade(string Id, string FromTeamId, string ToTeamId, List<string> OfferedPlayerIds, List<string> RequestedPlayerIds, string Status, string CreatedBy, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
public sealed record AuctionChatRequest(string Participant, string Text);
public sealed record AuctionTradeRequest(string Participant, string TargetTeamId, List<string> OfferPlayerIds, List<string> RequestPlayerIds);
public sealed record AuctionTradeResponse(string Participant, bool Accept);

public sealed class AuctionHub(AuctionDb db) : Hub
{
    public override async Task OnConnectedAsync()
    {
        var code = Context.GetHttpContext()?.Request.Query["room"].ToString()?.ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code) || code.Length != 12 || code.Any(character => !Uri.IsHexDigit(character)))
        {
            Context.Abort();
            return;
        }

        var http = Context.GetHttpContext();
        var rawToken = http?.Request.Query["access_token"].ToString();
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            var authorization = http?.Request.Headers.Authorization.ToString() ?? "";
            rawToken = authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? authorization[7..].Trim() : "";
        }
        if (string.IsNullOrWhiteSpace(rawToken)) { Context.Abort(); return; }

        var hash = AuctionAccessSecurity.Hash(rawToken);
        var access = await db.AccessTokens.AsNoTracking().SingleOrDefaultAsync(x =>
            x.RoomCode == code && x.TokenHash == hash && x.RevokedAt == null);
        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(x => x.Code == code);
        if (access is null || access.CreatedAt < DateTimeOffset.UtcNow.AddDays(-30) || room is null)
        {
            Context.Abort();
            return;
        }
        using var stateDocument = JsonDocument.Parse(room.StateJson);
        var participants = stateDocument.RootElement.GetProperty("participants").EnumerateArray()
            .Select(x => x.GetString() ?? "");
        if (!participants.Contains(access.Participant, StringComparer.OrdinalIgnoreCase))
        {
            Context.Abort();
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, code);
        await base.OnConnectedAsync();
    }
}

public static partial class AuctionModule
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Locks = new();
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true };
    private static readonly string[] FranchiseNames = ["Mumbai Mariners", "Chennai Kings", "Bengaluru Blazers", "Kolkata Knights", "Hyderabad Hawks", "Delhi Dynamos", "Rajasthan Royals", "Punjab Panthers", "Lucknow Lions", "Ahmedabad Titans"];

    public static void Map(WebApplication app)
    {
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuctionDb>();
            db.Database.EnsureCreated();
            if (db.Database.IsSqlite())
                db.Database.ExecuteSqlRaw("""
                    CREATE TABLE IF NOT EXISTS AuctionAccessTokens (
                        Id TEXT NOT NULL PRIMARY KEY,
                        RoomCode TEXT NOT NULL,
                        Participant TEXT NOT NULL,
                        IsHost INTEGER NOT NULL,
                        TokenHash TEXT NOT NULL,
                        CreatedAt TEXT NOT NULL,
                        RevokedAt TEXT NULL
                    );
                    CREATE UNIQUE INDEX IF NOT EXISTS IX_AuctionAccessTokens_RoomCode_TokenHash
                        ON AuctionAccessTokens (RoomCode, TokenHash);
                    """);
        }

        app.MapGet("/api/auction/franchises", (int? season, int count = 10) =>
        {
            if (count is < 2 or > 10 || (season.HasValue && IplAuctionHistory.Get(season.Value) is null))
                return Results.BadRequest(new { detail = "Choose a supported season and between 2 and 10 franchises." });
            return Results.Ok(new { franchises = IplAuctionHistory.TeamNames(season).Take(count).ToArray() });
        });
        app.MapGet("/api/auction/health", async (IHttpClientFactory factory, CancellationToken ct) => { var catalog = await AuctionPlayerCatalog.GetAsync(factory, ct); return Results.Ok(new { module = "StumpScore Auction Arena", version = "2.1.0", player_pool = catalog.Players.Count, player_source = catalog.Source, modes = new[] { "solo", "multiplayer" }, formats = new[] { "mega", "classic11", "sprint5" } }); });
        app.MapGet("/api/auction/ipl/seasons", () => Results.Ok(IplAuctionHistory.All.Select(profile => profile with
        {
            AuctionPoolReady = false,
            PoolStatus = "awaiting_verified_season_snapshot",
            PoolNote = "A complete auction entrant list and pre-auction franchise roster are required. No cross-season or sold-only fallback is allowed."
        })));
        app.MapGet("/api/auction/ipl/history/{season:int}", async (int season, IWebHostEnvironment env, CancellationToken ct) =>
        {
            var profile = IplAuctionHistory.Get(season);
            if (profile is null) return Results.NotFound(new { detail = "IPL season must be between 2008 and 2027." });
            var path = Path.Combine(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "data", "ipl-auction-history.json");
            if (!File.Exists(path))
                return Results.Ok(new { profile, available = false, note = "The historical player-level archive is not installed on this instance." });
            await using var stream = File.OpenRead(path);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = document.RootElement;
            if (season < 2018)
                return Results.Ok(new { profile, available = false, note = "Verified season summary and rules are available. Full player-level sale and bid records have not yet been integrated for this season." });
            var playerMap = root.GetProperty("players").EnumerateArray()
                .ToDictionary(x => x.GetProperty("player_id").GetString() ?? "", x => x.Clone());
            var contracts = root.GetProperty("seasons").EnumerateArray()
                .Where(x => x.GetProperty("season").GetString() == season.ToString())
                .Select(x => x.Clone()).ToList();
            var bids = root.GetProperty("bids").EnumerateArray()
                .Where(x => x.GetProperty("season").GetString() == season.ToString())
                .GroupBy(x => x.GetProperty("player_id").GetString() ?? "")
                .Select(group =>
                {
                    var rows = group.ToList();
                    var first = rows[0];
                    var id = first.GetProperty("player_id").GetString() ?? "";
                    return new
                    {
                        player_id = id,
                        name = first.GetProperty("name").GetString(),
                        winner = first.GetProperty("winner").GetString(),
                        sold_price_lakh = first.GetProperty("sold_price_lakh").GetString(),
                        rtm = first.GetProperty("rtm").GetString(),
                        bidders = first.GetProperty("bidders").GetString(),
                        auction_set = first.GetProperty("set").GetString(),
                        base_price_lakh = first.GetProperty("base_price_lakh").GetString(),
                        player = playerMap.TryGetValue(id, out var player) ? player : (JsonElement?)null,
                        bidding_history = rows.Select(x => new
                        {
                            team = x.GetProperty("bidding_team").GetString(),
                            bids = x.GetProperty("team_bids").GetString(),
                            last_bid_lakh = x.GetProperty("team_last_bid_lakh").GetString(),
                            won = x.GetProperty("won").GetString(),
                            underbidder = x.GetProperty("underbidder").GetString()
                        }).ToList()
                    };
                }).OrderByDescending(x => decimal.TryParse(x.sold_price_lakh, out var price) ? price : 0).ToList();
            return Results.Ok(new { profile, available = true, dataset = "iplt20players.com · CC BY 4.0", contracts, sold_players = bids });
        });
        app.MapGet("/api/auction/players", async (string? search, string? role, string? country, IHttpClientFactory factory, CancellationToken ct, int page = 1, int pageSize = 60) =>
        {
            var catalog = await AuctionPlayerCatalog.GetAsync(factory, ct);
            if (catalog.Players.Count == 0)
                return Results.Problem(catalog.Error ?? "The verified provider player catalogue is unavailable. No generated or demo players are added.", statusCode: StatusCodes.Status503ServiceUnavailable);
            page = Math.Clamp(page, 1, 100000);
            pageSize = Math.Clamp(pageSize <= 0 ? 60 : pageSize, 1, 100);
            IEnumerable<AuctionPlayer> rows = catalog.Players;
            if (!string.IsNullOrWhiteSpace(search)) rows = rows.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(role)) rows = rows.Where(p => p.Role.Equals(role, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(country)) rows = rows.Where(p => p.Country.Equals(country, StringComparison.OrdinalIgnoreCase));
            var total = rows.Count();
            var players = rows.OrderByDescending(p => p.Rating).ThenBy(p => p.Name)
                .Skip((page - 1) * pageSize).Take(pageSize).ToList();
            return Results.Ok(new
            {
                source = catalog.Source, total, page, page_size = pageSize,
                has_more = page * pageSize < total,
                countries = catalog.Players.Select(p => p.Country).Distinct().OrderBy(x => x),
                players
            });
        });
        app.MapGet("/api/auction/rooms", async (AuctionDb db, CancellationToken ct) =>
        {
            var rooms = await db.Rooms.Where(x => x.Status != "completed").OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
            return Results.Ok(rooms.Where(x => { var state = Read(x); return state.IsPublic && state.Players.All(p => p.ProviderId.HasValue); }).Select(x => new { x.Code, x.Name, x.Host, x.Mode, x.Status, x.CreatedAt, format = Read(x).Format, state = Read(x).Teams.Select(t => new { t.Id, t.Name, t.Purse, squad_size = t.Squad.Count }) }));
        });
        app.MapPost("/api/auction/rooms", async (AuctionCreateRequest request, AuctionDb db, IHttpClientFactory factory, IWebHostEnvironment env, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Host)) return Results.BadRequest(new { detail = "Room name and host name are required." });
            if (request.Name.Trim().Length > 60 || request.Host.Trim().Length > 32) return Results.BadRequest(new { detail = "Room names are limited to 60 characters and manager names to 32 characters." });
            if (request.Mode is not ("solo" or "multiplayer")) return Results.BadRequest(new { detail = "Mode must be solo or multiplayer." });
            var format = string.IsNullOrWhiteSpace(request.Format) ? "mega" : request.Format.Trim().ToLowerInvariant();
            if (format is not ("mega" or "classic11" or "sprint5"))
                return Results.UnprocessableEntity(new { detail = "Choose Mega Auction, 11-Classic or 5-Sprint." });
            var profile = request.IplSeason.HasValue ? IplAuctionHistory.Get(request.IplSeason.Value) : null;
            if (request.IplSeason.HasValue && profile is null)
                return Results.UnprocessableEntity(new { detail = "Choose an IPL season from 2008 to 2027." });
            var teamCount = profile?.TeamCount ?? request.TeamCount;
            var purse = profile?.PurseUnits ?? request.Purse;
            var squadLimit = profile?.MaxSquad ?? (format switch { "classic11" => 11, "sprint5" => 5, _ => request.SquadLimit });
            var overseasLimit = profile?.OverseasSquadLimit ?? request.OverseasLimit;
            var currency = profile?.Currency ?? "INR";
            if (teamCount is < 2 or > 10 || purse is < 100 or > 100000 || squadLimit < (format == "sprint5" ? 5 : 11) || squadLimit > 33 || overseasLimit is < 0 or > 11 || request.BidTimerSeconds is < 10 or > 60)
                return Results.UnprocessableEntity(new { detail = "Auction settings are outside supported limits." });
            var catalog = await AuctionPlayerCatalog.GetAsync(factory, ct);
            if (catalog.Players.Count < squadLimit)
                return Results.Problem(catalog.Error ?? $"The real-player catalogue currently has only {catalog.Players.Count} eligible records; at least {squadLimit} are required. Only provider player records are eligible.", statusCode: StatusCodes.Status503ServiceUnavailable);
            var code = NewCode();
            var franchiseNames = IplAuctionHistory.TeamNames(profile?.Season).Take(teamCount).ToList();
            var selectedFranchise = string.IsNullOrWhiteSpace(request.Franchise) ? franchiseNames[0] : request.Franchise.Trim();
            var selectedTeamIndex = franchiseNames.FindIndex(name => name.Equals(selectedFranchise, StringComparison.OrdinalIgnoreCase));
            if (selectedTeamIndex < 0) return Results.BadRequest(new { detail = "Choose a franchise available in the selected auction format and season." });
            var aiStyles = new[] { "aggressive", "value", "batting_first", "bowling_first", "all_rounder", "overseas_scout", "balanced" };
            var teams = franchiseNames.Select((name, i) =>
            {
                var teamPurse = profile?.TeamPurseUnits.TryGetValue(name, out var remaining) == true ? remaining : purse;
                return new AuctionTeam($"T{i + 1}", name, name.Split(' ').Last()[..Math.Min(3, name.Split(' ').Last().Length)].ToUpperInvariant(), i == selectedTeamIndex ? request.Host.Trim() : "AI Franchise", teamPurse, [], 0) { AiStyle = aiStyles[i % aiStyles.Length] };
            }).ToList();
            var participants = new List<string> { request.Host.Trim() };
            var seed = profile is null ? null : IplAuctionSeedBuilder.Build(env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), profile, catalog.Players, teams);
            if (profile is not null && seed is null)
                return Results.Problem($"IPL {profile.Season} cannot start yet: its complete, season-specific auction entrant pool and pre-auction franchise roster have not been verified and installed. StumpScore will not substitute current players, sold-only records, or players from another season.", statusCode: StatusCodes.Status503ServiceUnavailable);
            if (seed is not null) teams = seed.Teams;
            var auctionLots = seed?.AuctionLots ?? catalog.Players
                .Select(player => player with { BasePrice = currency == "USD" ? (player.Rating >= 90 ? 450m : player.Rating >= 80 ? 200m : 50m) : player.BasePrice })
                .OrderBy(_ => Random.Shared.Next()).Take(400).ToList();
            var allPlayers = seed is null ? auctionLots : auctionLots.Concat(seed.RetainedPlayers).DistinctBy(player => player.Id).ToList();
            var state = new AuctionState(1, code, request.Name.Trim(), request.Mode, "lobby", teamCount, purse, squadLimit, overseasLimit, request.BidTimerSeconds, -1, null, 0, null, teams, allPlayers, [], [], [], participants, null, null)
            {
                Format = format, IplSeason = profile?.Season, Currency = currency, IplAuctionType = profile?.AuctionType ?? "custom", AuctionLotCount = auctionLots.Count, MinimumSquad = profile?.MinSquad ?? (format == "sprint5" ? 5 : 11), HistoricalRosterNote = seed is null ? null : string.Join(" ", new[] { profile?.RetainedPlayersCount > seed.RetainedPlayers.Count ? $"Historical source loaded {seed.RetainedPlayers.Count} retained/carried contracts; official IPL retention count is {profile.RetainedPlayersCount}. Missing non-playing players are not invented." : null, profile?.OfficialShortlistCount > seed.AuctionLots.Count ? $"The official IPL {profile.Season} shortlist had {profile.OfficialShortlistCount} players; this replay source contains {seed.AuctionLots.Count} recorded sold-player lots, not the complete unsold list." : null }.Where(note => !string.IsNullOrWhiteSpace(note))), IsPublic = request.IsPublic, AutoFillBots = request.AutoFillBots,
                Activity = [new AuctionActivity(Guid.NewGuid().ToString("N"), "room_created", request.Host.Trim(), "Created the auction room.", DateTimeOffset.UtcNow)]
            };
            var room = new AuctionRoom { Code = code, Name = state.Name, Host = state.Participants[0], Mode = state.Mode, Status = state.Status, StateJson = JsonSerializer.Serialize(state, Json), CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow };
            db.Rooms.Add(room);
            var participantToken = AuctionAccessSecurity.CreateToken();
            db.AccessTokens.Add(new AuctionAccessToken
            {
                RoomCode = code, Participant = request.Host.Trim(), IsHost = true,
                TokenHash = AuctionAccessSecurity.Hash(participantToken), CreatedAt = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/auction/rooms/{code}", new { state, participant_token = participantToken });
        });
        app.MapGet("/api/auction/rooms/{code}", async (string code, AuctionDb db, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            return room is null ? Results.NotFound(new { detail = "Auction room not found." }) : Results.Ok(Read(room));
        });
        app.MapPost("/api/auction/rooms/{code}/join", async (string code, AuctionJoinRequest request, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
        {
            var key = code.ToUpperInvariant();
            var gate = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(ct);
            try
            {
                var room = await db.Rooms.FindAsync([key], ct);
                if (room is null) return Results.NotFound(new { detail = "Auction room not found." });
                var state = Read(room);
                try
                {
                    if (state.Players.Any(player => !player.ProviderId.HasValue)) throw new AuctionRuleException("This is an older room with sample players. Create a new room to auction real cricketers.");
                    if (state.Status != "lobby") throw new AuctionRuleException("This auction has already started.");
                    var participant = request.Participant?.Trim() ?? "";
                    if (participant.Length is < 1 or > 32) throw new AuctionRuleException("Enter a manager name of 1–32 characters.");
                    if (state.Mode == "solo") throw new AuctionRuleException("Solo rooms are controlled by one player and AI franchises.");
                    if (state.Participants.Any(p => p.Equals(participant, StringComparison.OrdinalIgnoreCase)))
                        throw new AuctionRuleException("That manager is already registered in this room. Reuse the original browser session or create a new room.");
                    var teamIndex = state.Teams.FindIndex(t => t.Id == request.TeamId);
                    if (teamIndex < 0) throw new AuctionRuleException("Choose a valid franchise.");
                    var team = state.Teams[teamIndex];
                    if (team.Owner != "AI Franchise") throw new AuctionRuleException("That franchise already has a manager. Choose another team.");

                    state.Participants.Add(participant);
                    state.Teams[teamIndex] = team with { Owner = participant };
                    AddActivity(state, "manager_joined", participant, $"Joined {team.Name}.");
                    var participantToken = AuctionAccessSecurity.CreateToken();
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    db.AccessTokens.Add(new AuctionAccessToken
                    {
                        RoomCode = key, Participant = participant, IsHost = false,
                        TokenHash = AuctionAccessSecurity.Hash(participantToken), CreatedAt = DateTimeOffset.UtcNow
                    });
                    room.StateJson = JsonSerializer.Serialize(state, Json);
                    room.Status = state.Status;
                    room.UpdatedAt = DateTimeOffset.UtcNow;
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    await hub.Clients.Group(key).SendAsync("AuctionUpdated", state, ct);
                    return Results.Ok(new { state, participant_token = participantToken });
                }
                catch (AuctionRuleException ex) { return Results.Conflict(new { detail = ex.Message }); }
            }
            finally { gate.Release(); }
        });
        app.MapPost("/api/auction/rooms/{code}/start", async (string code, string host, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
        {
            return await Mutate(code, db, hub, ct, state =>
            {
                if (!state.HostEquals(host)) throw new AuctionRuleException("Only the room host can start the auction.");
                if (state.Status != "lobby") throw new AuctionRuleException("Auction has already started.");
                if (state.Players.Any(player => !player.ProviderId.HasValue)) throw new AuctionRuleException("This is an older room with sample players. Create a new room to auction real cricketers.");
                if (state.Mode == "multiplayer" && state.Participants.Count < 2) throw new AuctionRuleException("Invite at least one other participant, or create a solo auction.");
                state = state with { Status = "live", CurrentPlayerIndex = 0, CurrentBid = 0, BidDeadline = DateTimeOffset.UtcNow.AddSeconds(state.BidTimerSeconds), NextAiActionAt = DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(4, 9)), LastResult = null };
                Working[code.ToUpperInvariant()] = state;
            });
        });
        app.MapPost("/api/auction/rooms/{code}/bid", async (string code, AuctionBidRequest request, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
        {
            return await Mutate(code, db, hub, ct, state =>
            {
                if (state.Status != "live") throw new AuctionRuleException("Bidding is not live.");
                if (state.IsPaused) throw new AuctionRuleException("The auction is paused.");
                if (state.RtmWindowOpen) throw new AuctionRuleException("The Right-to-Match window is open. New bids are closed for this player.");
                if (state.BidDeadline <= DateTimeOffset.UtcNow) throw new AuctionRuleException("The bidding timer has expired. Advance the auction.");
                var player = CurrentPlayer(state);
                var team = state.Teams.FirstOrDefault(t => t.Owner.Equals(request.Participant, StringComparison.OrdinalIgnoreCase));
                if (team is null) throw new AuctionRuleException("You do not control a franchise in this room.");
                if (state.HighestBidTeamId == team.Id) throw new AuctionRuleException("Your franchise already holds the highest bid.");
                var minimum = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid, state.Currency);
                if (request.Amount < minimum) throw new AuctionRuleException(state.Currency == "USD" ? $"Next valid bid is ${minimum:0.##} thousand." : $"Next valid bid is ₹{minimum:0.##} lakh.");
                if ((request.Amount - minimum) % Increment(minimum, state.Currency) != 0) throw new AuctionRuleException(state.Currency == "USD" ? $"Use valid bid steps of ${Increment(minimum, state.Currency):0.##} thousand." : $"Use valid bid steps of ₹{Increment(minimum, state.Currency):0.##} lakh.");
                if (request.Amount > team.Purse) throw new AuctionRuleException("This bid exceeds your remaining purse.");
                var minimumRoster = state.MinimumSquad > 0 ? state.MinimumSquad : (state.Format == "sprint5" ? 5 : 11);
                var minimumReserve = Math.Max(0, minimumRoster - (team.Squad.Count + 1)) * 50m;
                if (team.Purse - request.Amount < minimumReserve) throw new AuctionRuleException(state.Currency == "USD" ? $"Keep at least ${minimumReserve:0.##} thousand available to complete a {minimumRoster}-player squad." : $"Keep at least ₹{minimumReserve:0.##} lakh available to complete a {minimumRoster}-player squad.");
                if (team.Squad.Count >= state.SquadLimit) throw new AuctionRuleException("Your squad is full.");
                if (IsOverseas(player) && team.OverseasCount >= state.OverseasLimit) throw new AuctionRuleException("Your overseas-player quota is full.");
                state.BidHistory.Add(new AuctionBid(team.Id, team.Name, request.Participant, request.Amount, DateTimeOffset.UtcNow) { PlayerId = player.Id });
                state = state with { CurrentBid = request.Amount, HighestBidTeamId = team.Id, BidDeadline = DateTimeOffset.UtcNow.AddSeconds(state.BidTimerSeconds), NextAiActionAt = DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(4, 9)), LastResult = null };
                Working[code.ToUpperInvariant()] = state;
            });
        });
        app.MapPost("/api/auction/rooms/{code}/rtm", async (string code, AuctionRtmRequest request, AuctionDb db, IHubContext<AuctionHub> hub, HttpContext http, CancellationToken ct) =>
        {
            var participant = request.Participant?.Trim() ?? "";
            var rawToken = http.Request.Headers["X-Auction-Participant-Token"].ToString();
            if (string.IsNullOrWhiteSpace(participant) || string.IsNullOrWhiteSpace(rawToken))
                return Results.Unauthorized();
            var key = code.ToUpperInvariant();
            var tokenHash = AuctionAccessSecurity.Hash(rawToken);
            var authorized = await db.AccessTokens.AsNoTracking().AnyAsync(token =>
                token.RoomCode == key && token.Participant.ToLower() == participant.ToLower()
                && token.TokenHash == tokenHash && token.RevokedAt == null, ct);
            if (!authorized) return Results.Unauthorized();
            return await Mutate(code, db, hub, ct, state =>
            {
                var now = DateTimeOffset.UtcNow;
                if (!state.RtmWindowOpen || state.RtmDeadline is null || state.RtmDeadline <= now)
                    throw new AuctionRuleException("The Right-to-Match window is not open.");
                var player = CurrentPlayer(state);
                var teamIndex = state.Teams.FindIndex(team => team.Id == player.RtmTeamId
                    && team.Owner.Equals(participant, StringComparison.OrdinalIgnoreCase));
                if (teamIndex < 0) throw new AuctionRuleException("This franchise does not hold the Right to Match for this player.");
                var team = state.Teams[teamIndex];
                if (team.RtmRemaining <= 0) throw new AuctionRuleException("This franchise has no RTM cards remaining.");
                if (team.Purse < state.CurrentBid) throw new AuctionRuleException("Your remaining purse cannot match this bid.");
                state.Teams[teamIndex] = team with { RtmRemaining = team.RtmRemaining - 1 };
                state = state with { HighestBidTeamId = team.Id, RtmWindowOpen = false, RtmDeadline = null };
                AddActivity(state, "rtm_used", team.Name, $"Matched {MoneyLabel(state, state.CurrentBid)} for {player.Name} using RTM.");
                state = SettleAndMove(state, now);
                Working[key] = state;
            });
        });
        app.MapPost("/api/auction/rooms/{code}/advance", async (string code, string host, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
        {
            return await Mutate(code, db, hub, ct, state =>
            {
                if (!state.HostEquals(host)) throw new AuctionRuleException("Only the room host can advance the auction.");
                if (state.Status != "live") throw new AuctionRuleException("Auction is not live.");
                if (state.IsPaused) throw new AuctionRuleException("Resume the auction before advancing.");
                if (state.BidDeadline > DateTimeOffset.UtcNow) throw new AuctionRuleException("Wait for the bidding timer to expire.");
                state = SettleOrOpenRtm(state, DateTimeOffset.UtcNow);
                Working[code.ToUpperInvariant()] = state;
            });
        });
        app.MapPost("/api/auction/rooms/{code}/ai-bid", async (string code, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
        {
            return await Mutate(code, db, hub, ct, state =>
            {
                if (state.Status != "live") throw new AuctionRuleException("AI bidding is available while an auction is live.");
                if (state.IsPaused) throw new AuctionRuleException("The auction is paused.");
                var player = CurrentPlayer(state);
                var nextBid = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid, state.Currency);
                var candidates = state.Teams.Where(t => t.Owner == "AI Franchise" && t.Id != state.HighestBidTeamId && t.Purse >= nextBid + Math.Max(0, (state.MinimumSquad > 0 ? state.MinimumSquad : (state.Format == "sprint5" ? 5 : 11)) - (t.Squad.Count + 1)) * 50m && t.Squad.Count < state.SquadLimit && (!IsOverseas(player) || t.OverseasCount < state.OverseasLimit)).OrderByDescending(t => AiInterest(state, t, player)).ToList();
                var ai = candidates.FirstOrDefault(t => AiInterest(state, t, player) > 35 && Random.Shared.Next(100) < Math.Clamp(AiInterest(state, t, player), 5, 90));
                if (ai is null) throw new AuctionRuleException("No AI franchise is willing to bid at this price.");
                var amount = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid, state.Currency);
                state.BidHistory.Add(new AuctionBid(ai.Id, ai.Name, "AI Franchise", amount, DateTimeOffset.UtcNow) { PlayerId = player.Id });
                state = state with { CurrentBid = amount, HighestBidTeamId = ai.Id, BidDeadline = DateTimeOffset.UtcNow.AddSeconds(state.BidTimerSeconds), NextAiActionAt = DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(4, 9)), LastResult = $"{ai.Name} bids {amount:0.##} lakhs." };
                Working[code.ToUpperInvariant()] = state;
            });
        });
        app.MapGet("/api/auction/rooms/{code}/analysis", async (string code, AuctionDb db, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            if (room is null) return Results.NotFound(new { detail = "Auction room not found." });
            var state = Read(room);
            return Results.Ok(state.Teams.Select(t =>
            {
                var players = state.Players.Where(p => t.Squad.Contains(p.Id)).ToList();
                return new
                {
                    team = t.Name, owner = t.Owner, purse_remaining = t.Purse,
                    purse_spent = state.StartingPurse - t.Purse, players = players.Count,
                    overseas = t.OverseasCount, squad_rating = SquadRating(state, t),
                    player_names = players.Select(p => p.Name).ToList(),
                    role_counts = players.GroupBy(p => p.Role).ToDictionary(g => g.Key, g => g.Count()),
                    verdict = Verdict(state, t)
                };
            }).OrderByDescending(x => x.squad_rating));
        });
        app.MapGet("/api/auction/rooms/{code}/squads", async (string code, AuctionDb db, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            if (room is null) return Results.NotFound(new { detail = "Auction room not found." });
            var state = Read(room);
            return Results.Ok(state.Teams.Select(t =>
            {
                var players = state.Players.Where(p => t.Squad.Contains(p.Id)).ToList();
                return new
                {
                    t.Id, t.Name, t.ShortName, t.Owner, purse_remaining = t.Purse,
                    purse_spent = state.StartingPurse - t.Purse, squad_size = players.Count,
                    t.OverseasCount, players,
                    role_counts = players.GroupBy(p => p.Role).ToDictionary(g => g.Key, g => g.Count()),
                    squad_rating = SquadRating(state, t), verdict = Verdict(state, t)
                };
            }));
        });
        app.MapPost("/api/auction/rooms/{code}/skip", async (string code, string host, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
        {
            return await Mutate(code, db, hub, ct, state =>
            {
                if (!state.HostEquals(host)) throw new AuctionRuleException("Only the room host can skip a player.");
                if (state.Status != "live") throw new AuctionRuleException("Auction is not live.");
                if (state.IsPaused) throw new AuctionRuleException("Resume the auction before skipping a player.");
                if (state.HighestBidTeamId is not null) throw new AuctionRuleException("A player with an active bid cannot be skipped. Let the timer finish.");
                var player = CurrentPlayer(state);
                state.UnsoldPlayerIds.Add(player.Id);
                var next = state.CurrentPlayerIndex + 1;
                if (next >= state.Players.Count)
                {
                    var champion = state.Teams.OrderByDescending(t => SquadRating(state, t)).First();
                    state = state with { Status = "completed", CurrentBid = 0, HighestBidTeamId = null, BidDeadline = null, ChampionTeamId = champion.Id, LastResult = $"{player.Name} passed. Auction complete. {champion.Name} leads the squad ratings." };
                }
                else state = state with { CurrentPlayerIndex = next, CurrentBid = 0, HighestBidTeamId = null, BidDeadline = DateTimeOffset.UtcNow.AddSeconds(state.BidTimerSeconds), NextAiActionAt = DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(4, 9)), LastResult = $"{player.Name} passed and is marked UNSOLD." };
                Working[code.ToUpperInvariant()] = state;
            });
        });
        app.MapGet("/api/auction/rooms/{code}/export", async (string code, AuctionDb db, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            if (room is null) return Results.NotFound(new { detail = "Auction room not found." });
            var state = Read(room);
            return Results.Ok(new
            {
                product = "StumpScore Auction Arena", state.Code, state.Name, state.Mode, state.Status,
                generated_at = DateTimeOffset.UtcNow, state.StartingPurse, state.SquadLimit, state.OverseasLimit,
                teams = state.Teams.Select(t => new
                {
                    t.Name, t.Owner, t.Purse, purse_spent = state.StartingPurse - t.Purse,
                    t.OverseasCount, squad_rating = SquadRating(state, t),
                    players = state.Players.Where(p => t.Squad.Contains(p.Id))
                }),
                sold_count = state.SoldPlayerIds.Count, unsold_count = state.UnsoldPlayerIds.Count,
                sold_players = state.SoldPlayerIds.Select(id =>
                {
                    var player = state.Players.FirstOrDefault(p => p.Id == id);
                    var settlement = player is null ? null : state.Activity.LastOrDefault(a =>
                        a.Type == "sold" && a.Summary.StartsWith(player.Name + " sold for ", StringComparison.OrdinalIgnoreCase));
                    return new
                    {
                        player,
                        winning_franchise = settlement?.Actor,
                        final_price = settlement is null ? null : settlement.Summary[(settlement.Summary.IndexOf(" sold for ", StringComparison.OrdinalIgnoreCase) + 10)..].TrimEnd('.'),
                        settlement_time = settlement?.At
                    };
                }).ToList(),
                unsold_players = state.UnsoldPlayerIds.Select(id => state.Players.FirstOrDefault(p => p.Id == id)).Where(p => p is not null),
                bid_history = state.BidHistory.Select(bid => new
                {
                    bid.PlayerId,
                    player = bid.PlayerId is null ? null : state.Players.FirstOrDefault(player => player.Id == bid.PlayerId)?.Name,
                    bid.TeamId,
                    bid.TeamName,
                    bid.Participant,
                    bid.Amount,
                    bid.At
                })
            });
        });
        app.MapHub<AuctionHub>("/hubs/auction");
        MapAdvanced(app);
    }

    private static readonly ConcurrentDictionary<string, AuctionState> Working = new();
    private static async Task<IResult> Mutate(string code, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct, Action<AuctionState> action)
    {
        var key = code.ToUpperInvariant();
        var gate = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var room = await db.Rooms.FindAsync([key], ct);
            if (room is null) return Results.NotFound(new { detail = "Auction room not found." });
            var state = Read(room);
            Working[code.ToUpperInvariant()] = state;
            try { action(state); state = Working[key]; }
            catch (AuctionRuleException ex) { return Results.Conflict(new { detail = ex.Message }); }
            room.StateJson = JsonSerializer.Serialize(state, Json);
            room.Status = state.Status;
            room.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            await hub.Clients.Group(key).SendAsync("AuctionUpdated", state, ct);
            return Results.Ok(state);
        }
        finally { gate.Release(); }
    }
    private static AuctionState Read(AuctionRoom room) => JsonSerializer.Deserialize<AuctionState>(room.StateJson, Json) ?? throw new InvalidOperationException("Auction room state is invalid.");
    private static string NewCode() => Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
    private static int LotCount(AuctionState s) => s.AuctionLotCount > 0 ? s.AuctionLotCount : s.Players.Count;
    private static AuctionPlayer CurrentPlayer(AuctionState s) => s.Players[s.CurrentPlayerIndex];
    private static bool IsOverseas(AuctionPlayer p) => p.Country != "India";
    private static decimal Increment(decimal bid, string currency = "INR") => currency == "USD" ? (bid < 500 ? 10 : bid < 2000 ? 25 : 50) : bid < 100 ? 5 : bid < 500 ? 10 : bid < 1000 ? 20 : 25;
    private static string MoneyLabel(AuctionState state, decimal amount) => state.Currency == "USD" ? $"${amount:0.##} thousand" : $"₹{amount:0.##} lakh";
    private static int AiInterest(AuctionState s, AuctionTeam t, AuctionPlayer p)
    {
        var squad = s.Players.Where(x => t.Squad.Contains(x.Id)).ToList();
        var sameRole = squad.Count(x => x.Role == p.Role);
        var roleNeed = s.Format == "sprint5"
            ? p.Role switch
            {
                "Batter" => Math.Max(0, 1 - squad.Count(x => x.Role == "Batter")) * 10,
                "Wicketkeeper" => squad.Any(x => x.Role == "Wicketkeeper") ? -22 : 18,
                "All-rounder" => Math.Max(0, 1 - squad.Count(x => x.Role == "All-rounder")) * 10,
                "Fast bowler" => Math.Max(0, 1 - squad.Count(x => x.Role == "Fast bowler")) * 9,
                "Spinner" => Math.Max(0, 1 - squad.Count(x => x.Role == "Spinner")) * 9,
                _ => 0
            }
            : p.Role switch
            {
                "Batter" => Math.Max(0, 5 - squad.Count(x => x.Role == "Batter")) * 3,
                "Wicketkeeper" => squad.Any(x => x.Role == "Wicketkeeper") ? -18 : 16,
                "All-rounder" => Math.Max(0, 3 - squad.Count(x => x.Role == "All-rounder")) * 4,
                "Fast bowler" => Math.Max(0, 4 - squad.Count(x => x.Role == "Fast bowler")) * 4,
                "Spinner" => Math.Max(0, 2 - squad.Count(x => x.Role == "Spinner")) * 4,
                _ => 0
            };
        var styleNeed = t.AiStyle switch
        {
            "aggressive" => p.Rating >= 85 ? 10 : 0,
            "value" => p.BasePrice <= 50 ? 12 : p.BasePrice >= 200 ? -10 : 0,
            "batting_first" => p.Role == "Batter" ? 15 : p.Role == "Wicketkeeper" ? 8 : -4,
            "bowling_first" => p.Role is "Fast bowler" or "Spinner" ? 15 : p.Role == "All-rounder" ? 5 : -4,
            "all_rounder" => p.Role == "All-rounder" ? 18 : -5,
            "overseas_scout" => IsOverseas(p) ? 14 : -3,
            _ => 0
        };
        return p.Rating + roleNeed + styleNeed - (sameRole * 4) - (t.Squad.Count * 2) - (t.Purse < p.BasePrice * 3 ? 25 : 0);
    }
    private static int SquadRating(AuctionState s, AuctionTeam t) => t.Squad.Count == 0 ? 0 : (int)Math.Round(t.Squad.Sum(id => s.Players.First(p => p.Id == id).Rating) / (double)t.Squad.Count);
    private static string Verdict(AuctionState s, AuctionTeam t)
    {
        var squad = s.Players.Where(p => t.Squad.Contains(p.Id)).ToList();
        if (squad.Count < s.MinimumSquad) return $"Incomplete squad: {squad.Count}/{s.MinimumSquad} players.";
        var batters = squad.Count(p => p.Role == "Batter");
        var keepers = squad.Count(p => p.Role == "Wicketkeeper");
        var allRounders = squad.Count(p => p.Role == "All-rounder");
        var pace = squad.Count(p => p.Role == "Fast bowler");
        var spin = squad.Count(p => p.Role == "Spinner");
        var gaps = new List<string>();
        if (batters < 4) gaps.Add("top-order batting");
        if (keepers == 0) gaps.Add("a wicketkeeper");
        if (allRounders < 2) gaps.Add("all-round depth");
        if (pace < 3) gaps.Add("pace bowling");
        if (spin < 1) gaps.Add("spin bowling");
        if (gaps.Count > 0) return "Squad needs " + string.Join(", ", gaps) + ".";
        return SquadRating(s, t) >= 88 ? "Elite, well-balanced squad with strong depth." : SquadRating(s, t) >= 82 ? "Competitive, balanced squad. Look for impact upgrades." : "Balanced structure; improve overall player quality.";
    }
    private static class StateExtensions { }
    private static bool HostEquals(this AuctionState state, string host) => state.Participants.Any(p => p.Equals(host, StringComparison.OrdinalIgnoreCase)) && state.Participants[0].Equals(host, StringComparison.OrdinalIgnoreCase);
}
public sealed class AuctionRuleException(string message) : Exception(message);
