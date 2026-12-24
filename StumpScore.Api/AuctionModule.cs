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

public sealed record AuctionCreateRequest(string Name, string Host, string Mode = "multiplayer", int TeamCount = 10, decimal Purse = 12000, int SquadLimit = 25, int OverseasLimit = 8, int BidTimerSeconds = 20, string Format = "mega", bool IsPublic = true, bool AutoFillBots = true);
public sealed record AuctionJoinRequest(string Participant, string TeamId);
public sealed record AuctionBidRequest(string Participant, decimal Amount);
public sealed record AuctionPlayer(string Id, string Name, string Country, string Role, decimal BasePrice, string BattingStyle, string BowlingStyle, int Rating);
public sealed record AuctionTeam(string Id, string Name, string ShortName, string Owner, decimal Purse, List<string> Squad, int OverseasCount);
public sealed record AuctionBid(string TeamId, string TeamName, string Participant, decimal Amount, DateTimeOffset At);
public sealed record AuctionState(
    int Version, string Code, string Name, string Mode, string Status, int TeamCount,
    decimal StartingPurse, int SquadLimit, int OverseasLimit, int BidTimerSeconds,
    int CurrentPlayerIndex, DateTimeOffset? BidDeadline, decimal CurrentBid,
    string? HighestBidTeamId, List<AuctionTeam> Teams, List<AuctionPlayer> Players,
    List<AuctionBid> BidHistory, List<string> SoldPlayerIds, List<string> UnsoldPlayerIds,
    List<string> Participants, string? LastResult, string? ChampionTeamId)
{
    public string Format { get; init; } = "mega";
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
        var tokenExpiry = DateTimeOffset.UtcNow.AddDays(-30);
        var access = await db.AccessTokens.AsNoTracking().SingleOrDefaultAsync(x =>
            x.RoomCode == code && x.TokenHash == hash && x.RevokedAt == null
            && x.CreatedAt >= tokenExpiry);
        var room = await db.Rooms.AsNoTracking().SingleOrDefaultAsync(x => x.Code == code);
        if (access is null || room is null)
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
    private static readonly List<AuctionPlayer> PlayerPool =
    [
        new("p01","Arjun Mehta","India","Batter",200,"Right-hand","None",91),
        new("p02","Dev Malhotra","India","Batter",150,"Left-hand","Right-arm off-spin",88),
        new("p03","Rohan Iyer","India","Wicketkeeper",100,"Right-hand","None",86),
        new("p04","Kabir Rao","India","All-rounder",200,"Right-hand","Right-arm medium",92),
        new("p05","Nikhil Varma","India","Fast bowler",150,"Right-hand","Right-arm fast",89),
        new("p06","Aarav Singh","India","Spinner",100,"Left-hand","Left-arm wrist spin",87),
        new("p07","Ishaan Kapoor","India","Batter",50,"Right-hand","None",78),
        new("p08","Vihaan Reddy","India","All-rounder",100,"Left-hand","Left-arm orthodox",84),
        new("p09","Yash Desai","India","Fast bowler",75,"Right-hand","Right-arm fast",81),
        new("p10","Manav Joshi","India","Wicketkeeper",75,"Left-hand","None",80),
        new("p11","Noah Williams","Australia","Batter",200,"Left-hand","None",93),
        new("p12","Liam Carter","Australia","All-rounder",200,"Right-hand","Right-arm fast",94),
        new("p13","Oliver James","England","Fast bowler",150,"Right-hand","Right-arm fast",90),
        new("p14","Harry Brooks","England","Batter",150,"Right-hand","Right-arm medium",89),
        new("p15","Kane Mitchell","New Zealand","Batter",150,"Right-hand","Right-arm medium",91),
        new("p16","Finn Taylor","New Zealand","Wicketkeeper",100,"Left-hand","None",85),
        new("p17","Aiden van der Merwe","South Africa","Fast bowler",150,"Right-hand","Right-arm fast",92),
        new("p18","Marco Petersen","South Africa","All-rounder",200,"Left-hand","Right-arm fast",93),
        new("p19","Faris Rahman","Afghanistan","Spinner",200,"Right-hand","Leg-spin",95),
        new("p20","Faris Ahmed","Afghanistan","All-rounder",100,"Left-hand","Left-arm wrist spin",87),
        new("p21","Shan Perera","Sri Lanka","Batter",100,"Right-hand","None",86),
        new("p22","Dilan Fernando","Sri Lanka","Spinner",75,"Left-hand","Left-arm orthodox",83),
        new("p23","Imran Qureshi","Pakistan","Fast bowler",150,"Right-hand","Right-arm fast",91),
        new("p24","Zayan Malik","Pakistan","Batter",100,"Left-hand","None",85),
        new("p25","Temba Ndlovu","South Africa","Wicketkeeper",75,"Right-hand","None",82),
        new("p26","Kieran Joseph","West Indies","All-rounder",150,"Right-hand","Right-arm medium-fast",90),
        new("p27","Darius King","West Indies","All-rounder",200,"Right-hand","Right-arm fast",94),
        new("p28","Mikael James","West Indies","Wicketkeeper",200,"Left-hand","None",92),
        new("p29","Ethan Clarke","Australia","Spinner",75,"Right-hand","Leg-spin",82),
        new("p30","Samir Khan","India","Fast bowler",50,"Right-hand","Right-arm medium",77)
    ];

    static AuctionModule()
    {
        string[] firstNames = ["Aarush","Akhil","Aman","Anirudh","Arnav","Atharv","Dev","Dhruv","Eshan","Harsh","Ishan","Kartik","Krish","Kunal","Laksh","Madhav","Manav","Mihir","Neel","Nirav","Om","Pranav","Reyansh","Ritvik","Rudra","Samar","Shaurya","Tanay","Ved","Vihaan"];
        string[] surnames = ["Bhat","Chawla","Deshmukh","Ghosh","Iyer","Jain","Kapoor","Kulkarni","Malik","Menon","Mishra","Nair","Pandey","Patel","Rao","Reddy","Saxena","Shah","Sharma","Shetty","Singh","Sinha","Thakur","Varma","Verma","Yadav","Bose","Dutta","Khan","Joshi"];
        string[] countries = ["India","Australia","England","New Zealand","South Africa","Afghanistan","Sri Lanka","Pakistan","West Indies"];
        string[] roles = ["Batter","Batter","Wicketkeeper","All-rounder","Fast bowler","Spinner"];
        for (var i = 0; i < 270; i++)
        {
            var role = roles[i % roles.Length];
            var country = countries[(i * 7) % countries.Length];
            var rating = 66 + ((i * 17) % 33);
            var basePrice = rating >= 94 ? 200m : rating >= 88 ? 150m : rating >= 80 ? 100m : rating >= 73 ? 75m : 50m;
            var batting = i % 2 == 0 ? "Right-hand" : "Left-hand";
            var bowling = role switch
            {
                "Fast bowler" => i % 2 == 0 ? "Right-arm fast" : "Left-arm fast",
                "Spinner" => i % 2 == 0 ? "Leg-spin" : "Left-arm orthodox",
                "All-rounder" => i % 2 == 0 ? "Right-arm medium" : "Off-spin",
                _ => "None"
            };
            var name = firstNames[i % firstNames.Length] + " " + surnames[(i / firstNames.Length) % surnames.Length];
            PlayerPool.Add(new AuctionPlayer($"sim{i + 1:000}", name, country, role, basePrice, batting, bowling, rating));
        }
    }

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

        app.MapGet("/api/auction/health", () => Results.Ok(new { module = "StumpScore Auction Arena", version = "2.0.0", player_pool = PlayerPool.Count, modes = new[] { "solo", "multiplayer" }, formats = new[] { "mega", "classic11", "sprint5" } }));
        app.MapGet("/api/auction/players", (string? search, string? role, string? country) =>
        {
            var rows = PlayerPool.AsEnumerable();
            if (!string.IsNullOrWhiteSpace(search)) rows = rows.Where(p => p.Name.Contains(search, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(role)) rows = rows.Where(p => p.Role.Equals(role, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(country)) rows = rows.Where(p => p.Country.Equals(country, StringComparison.OrdinalIgnoreCase));
            return Results.Ok(new { source = "StumpScore fictional simulation pool; not official player rosters or real-world player valuations.", total = rows.Count(), players = rows.OrderByDescending(p => p.Rating) });
        });
        app.MapGet("/api/auction/rooms", async (AuctionDb db, CancellationToken ct) =>
        {
            var rooms = await db.Rooms.Where(x => x.Status != "completed").OrderByDescending(x => x.CreatedAt).Take(100).ToListAsync(ct);
            return Results.Ok(rooms.Where(x => Read(x).IsPublic).Select(x => new { x.Code, x.Name, x.Host, x.Mode, x.Status, x.CreatedAt, format = Read(x).Format, state = Read(x).Teams.Select(t => new { t.Id, t.Name, t.Purse, squad_size = t.Squad.Count }) }));
        });
        app.MapPost("/api/auction/rooms", async (AuctionCreateRequest request, AuctionDb db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Host)) return Results.BadRequest(new { detail = "Room name and host name are required." });
            if (request.Name.Trim().Length > 60 || request.Host.Trim().Length > 32) return Results.BadRequest(new { detail = "Room names are limited to 60 characters and manager names to 32 characters." });
            if (request.Mode is not ("solo" or "multiplayer")) return Results.BadRequest(new { detail = "Mode must be solo or multiplayer." });
            var format = string.IsNullOrWhiteSpace(request.Format) ? "mega" : request.Format.Trim().ToLowerInvariant();
            if (format is not ("mega" or "classic11" or "sprint5"))
                return Results.UnprocessableEntity(new { detail = "Choose Mega Auction, 11-Classic or 5-Sprint." });
            var squadLimit = format switch { "classic11" => 11, "sprint5" => 5, _ => request.SquadLimit };
            if (request.TeamCount is < 2 or > 10 || request.Purse is < 100 or > 100000 || squadLimit < (format == "sprint5" ? 5 : 11) || squadLimit > 30 || request.OverseasLimit is < 0 or > 8 || request.BidTimerSeconds is < 10 or > 60)
                return Results.UnprocessableEntity(new { detail = "Auction settings are outside supported limits." });
            var code = NewCode();
            var teams = FranchiseNames.Take(request.TeamCount).Select((name, i) => new AuctionTeam($"T{i + 1}", name, name.Split(' ').Last()[..Math.Min(3, name.Split(' ').Last().Length)].ToUpperInvariant(), i == 0 ? request.Host.Trim() : "AI Franchise", request.Purse, [], 0)).ToList();
            var participants = new List<string> { request.Host.Trim() };
            var state = new AuctionState(1, code, request.Name.Trim(), request.Mode, "lobby", request.TeamCount, request.Purse, squadLimit, request.OverseasLimit, request.BidTimerSeconds, -1, null, 0, null, teams, PlayerPool.OrderBy(_ => Random.Shared.Next()).ToList(), [], [], [], participants, null, null)
            {
                Format = format, IsPublic = request.IsPublic, AutoFillBots = request.AutoFillBots,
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
                if (state.BidDeadline <= DateTimeOffset.UtcNow) throw new AuctionRuleException("The bidding timer has expired. Advance the auction.");
                var player = CurrentPlayer(state);
                var team = state.Teams.FirstOrDefault(t => t.Owner.Equals(request.Participant, StringComparison.OrdinalIgnoreCase));
                if (team is null) throw new AuctionRuleException("You do not control a franchise in this room.");
                if (state.HighestBidTeamId == team.Id) throw new AuctionRuleException("Your franchise already holds the highest bid.");
                var minimum = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid);
                if (request.Amount < minimum) throw new AuctionRuleException($"Next valid bid is {minimum:0.##} lakhs.");
                if ((request.Amount - minimum) % Increment(minimum) != 0) throw new AuctionRuleException($"Use valid bid steps of ₹{Increment(minimum):0.##} lakh.");
                if (request.Amount > team.Purse) throw new AuctionRuleException("This bid exceeds your remaining purse.");
                var minimumRoster = state.Format == "sprint5" ? 5 : 11;
                var minimumReserve = Math.Max(0, minimumRoster - (team.Squad.Count + 1)) * 50m;
                if (team.Purse - request.Amount < minimumReserve) throw new AuctionRuleException($"Keep at least ₹{minimumReserve:0.##} lakh available to complete a {minimumRoster}-player squad.");
                if (team.Squad.Count >= state.SquadLimit) throw new AuctionRuleException("Your squad is full.");
                if (IsOverseas(player) && team.OverseasCount >= state.OverseasLimit) throw new AuctionRuleException("Your overseas-player quota is full.");
                state.BidHistory.Add(new AuctionBid(team.Id, team.Name, request.Participant, request.Amount, DateTimeOffset.UtcNow));
                state = state with { CurrentBid = request.Amount, HighestBidTeamId = team.Id, BidDeadline = DateTimeOffset.UtcNow.AddSeconds(state.BidTimerSeconds), NextAiActionAt = DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(4, 9)), LastResult = null };
                Working[code.ToUpperInvariant()] = state;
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
                var player = CurrentPlayer(state);
                if (state.HighestBidTeamId is not null)
                {
                    var index = state.Teams.FindIndex(t => t.Id == state.HighestBidTeamId);
                    var team = state.Teams[index];
                    state.Teams[index] = team with { Purse = team.Purse - state.CurrentBid, Squad = [.. team.Squad, player.Id], OverseasCount = team.OverseasCount + (IsOverseas(player) ? 1 : 0) };
                    state.SoldPlayerIds.Add(player.Id);
                    state = state with { LastResult = $"{player.Name} SOLD to {team.Name} for {state.CurrentBid:0.##} lakhs." };
                }
                else
                {
                    state.UnsoldPlayerIds.Add(player.Id);
                    state = state with { LastResult = $"{player.Name} went UNSOLD." };
                }
                var next = state.CurrentPlayerIndex + 1;
                if (next >= state.Players.Count)
                {
                    var champion = state.Teams.OrderByDescending(t => SquadRating(state, t)).First();
                    state = state with { Status = "completed", CurrentPlayerIndex = state.CurrentPlayerIndex, CurrentBid = 0, HighestBidTeamId = null, BidDeadline = null, ChampionTeamId = champion.Id, LastResult = $"Auction complete. {champion.Name} leads the squad ratings." };
                }
                else state = state with { CurrentPlayerIndex = next, CurrentBid = 0, HighestBidTeamId = null, BidDeadline = DateTimeOffset.UtcNow.AddSeconds(state.BidTimerSeconds), NextAiActionAt = DateTimeOffset.UtcNow.AddSeconds(Random.Shared.Next(4, 9)) };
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
                var nextBid = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid);
                var candidates = state.Teams.Where(t => t.Owner == "AI Franchise" && t.Id != state.HighestBidTeamId && t.Purse >= nextBid + Math.Max(0, (state.Format == "sprint5" ? 5 : 11) - (t.Squad.Count + 1)) * 50m && t.Squad.Count < state.SquadLimit && (!IsOverseas(player) || t.OverseasCount < state.OverseasLimit)).OrderByDescending(t => AiInterest(state, t, player)).ToList();
                var ai = candidates.FirstOrDefault(t => AiInterest(state, t, player) > 35 && Random.Shared.Next(100) < Math.Clamp(AiInterest(state, t, player), 5, 90));
                if (ai is null) throw new AuctionRuleException("No AI franchise is willing to bid at this price.");
                var amount = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid);
                state.BidHistory.Add(new AuctionBid(ai.Id, ai.Name, "AI Franchise", amount, DateTimeOffset.UtcNow));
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
                bid_history = state.BidHistory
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
    private static AuctionPlayer CurrentPlayer(AuctionState s) => s.Players[s.CurrentPlayerIndex];
    private static bool IsOverseas(AuctionPlayer p) => p.Country != "India";
    private static decimal Increment(decimal bid) => bid < 100 ? 5 : bid < 500 ? 10 : bid < 1000 ? 20 : 25;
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
        return p.Rating + roleNeed - (sameRole * 4) - (t.Squad.Count * 2) - (t.Purse < p.BasePrice * 3 ? 25 : 0);
    }
    private static int SquadRating(AuctionState s, AuctionTeam t) => t.Squad.Count == 0 ? 0 : (int)Math.Round(t.Squad.Sum(id => s.Players.First(p => p.Id == id).Rating) / (double)t.Squad.Count);
    private static string Verdict(AuctionState s, AuctionTeam t)
    {
        var squad = s.Players.Where(p => t.Squad.Contains(p.Id)).ToList();
        if (squad.Count < 11) return "Needs more players before a balanced XI can be assessed.";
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
