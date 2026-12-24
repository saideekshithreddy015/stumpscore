using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

public static partial class AuctionModule
{
    private static readonly ConcurrentDictionary<string, DateTimeOffset> ScoutCooldowns = new();
    private static void MapAdvanced(WebApplication app)
    {
        app.MapGet("/api/auction/time", () => Results.Ok(new { server_time = DateTimeOffset.UtcNow }));

        app.MapGet("/api/auction/formats", () => Results.Ok(new[]
        {
            new { id = "mega", name = "Mega Auction", squad_limit = "11–25", description = "Full franchise rebuild with purse strategy and overseas quotas." },
            new { id = "classic11", name = "11-Classic", squad_limit = "11", description = "Build an exact playing XI. Every slot matters." },
            new { id = "sprint5", name = "5-Sprint", squad_limit = "5", description = "Fast auction format for compact, high-impact squads." }
        }));

        app.MapGet("/api/auction/stats", async (AuctionDb db, CancellationToken ct) =>
        {
            var rooms = await db.Rooms.AsNoTracking().ToListAsync(ct);
            var states = rooms.Select(Read).ToList();
            return Results.Ok(new
            {
                total_auctions = states.Count,
                completed_auctions = states.Count(x => x.Status == "completed"),
                live_auctions = states.Count(x => x.Status == "live"),
                total_players_sold = states.Sum(x => x.SoldPlayerIds.Count),
                total_bids = states.Sum(x => x.BidHistory.Count),
                total_participants = states.Sum(x => x.Participants.Count),
                formats = states.GroupBy(x => x.Format).ToDictionary(x => x.Key, x => x.Count())
            });
        });

        app.MapGet("/api/auction/rooms/{code}/history", async (string code, AuctionDb db, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            if (room is null) return (IResult)Results.NotFound(new { detail = "Auction room not found." });
            var state = Read(room);
            return Results.Ok(new { room = room.Code, bids = state.BidHistory, sold = state.SoldPlayerIds, unsold = state.UnsoldPlayerIds });
        });

        app.MapGet("/api/auction/rooms/{code}/activity", async (string code, AuctionDb db, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            if (room is null) return (IResult)Results.NotFound(new { detail = "Auction room not found." });
            return Results.Ok(Read(room).Activity.OrderByDescending(x => x.At).Take(100));
        });

        app.MapPost("/api/auction/rooms/{code}/chat", async (string code, AuctionChatRequest request, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
            await Mutate(code, db, hub, ct, state =>
            {
                var participant = request.Participant?.Trim() ?? "";
                var message = request.Text?.Trim() ?? "";
                if (!state.Participants.Any(x => x.Equals(participant, StringComparison.OrdinalIgnoreCase)))
                    throw new AuctionRuleException("Join this room before using auction chat.");
                if (message.Length is < 1 or > 300) throw new AuctionRuleException("Chat messages must contain 1–300 characters.");
                state.Messages.Add(new AuctionMessage(Guid.NewGuid().ToString("N"), participant, message, DateTimeOffset.UtcNow));
                if (state.Messages.Count > 100) state.Messages.RemoveRange(0, state.Messages.Count - 100);
                AddActivity(state, "chat", participant, "Sent a room message.");
                Working[code.ToUpperInvariant()] = state;
            }));

        app.MapPost("/api/auction/rooms/{code}/pass", async (string code, AuctionChatRequest request, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
            await Mutate(code, db, hub, ct, state =>
            {
                if (state.Status != "live" || state.IsPaused) throw new AuctionRuleException("The auction is not accepting pass votes.");
                if (state.HighestBidTeamId is not null) throw new AuctionRuleException("A live highest bid is protected. The lot cannot be passed.");
                var participant = request.Participant?.Trim() ?? "";
                if (!state.Participants.Any(x => x.Equals(participant, StringComparison.OrdinalIgnoreCase)))
                    throw new AuctionRuleException("Only room participants can vote to pass.");
                var votes = state.PassVotes.TryGetValue(state.Players[state.CurrentPlayerIndex].Id, out var existing) ? existing : [];
                if (!votes.Contains(participant, StringComparer.OrdinalIgnoreCase)) votes.Add(participant);
                state.PassVotes[state.Players[state.CurrentPlayerIndex].Id] = votes;
                AddActivity(state, "pass_vote", participant, "Voted to pass the current player.");
                if (state.Participants.All(p => votes.Contains(p, StringComparer.OrdinalIgnoreCase)))
                    state = SettleAndMove(state, DateTimeOffset.UtcNow, forceUnsold: true);
                else state = state with { LastResult = $"Pass votes: {votes.Count}/{state.Participants.Count}." };
                Working[code.ToUpperInvariant()] = state;
            }));

        app.MapPost("/api/auction/rooms/{code}/pause", async (string code, string host, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
            await Mutate(code, db, hub, ct, state =>
            {
                if (!state.HostEquals(host)) throw new AuctionRuleException("Only the host can pause the auction.");
                if (state.Status != "live" || state.IsPaused) throw new AuctionRuleException("This auction cannot be paused right now.");
                state = state with { IsPaused = true, PausedAt = DateTimeOffset.UtcNow, NextAiActionAt = null };
                AddActivity(state, "paused", host, "Paused the auction clock.");
                Working[code.ToUpperInvariant()] = state;
            }));

        app.MapPost("/api/auction/rooms/{code}/resume", async (string code, string host, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
            await Mutate(code, db, hub, ct, state =>
            {
                if (!state.HostEquals(host)) throw new AuctionRuleException("Only the host can resume the auction.");
                if (!state.IsPaused || state.PausedAt is null) throw new AuctionRuleException("This auction is not paused.");
                var now = DateTimeOffset.UtcNow;
                var pausedFor = now - state.PausedAt.Value;
                state = state with
                {
                    IsPaused = false, PausedAt = null,
                    BidDeadline = state.BidDeadline?.Add(pausedFor),
                    RtmDeadline = state.RtmDeadline?.Add(pausedFor),
                    NextAiActionAt = now.AddSeconds(Random.Shared.Next(4, 9))
                };
                AddActivity(state, "resumed", host, "Resumed the auction clock.");
                Working[code.ToUpperInvariant()] = state;
            }));

        app.MapPost("/api/auction/rooms/{code}/finish", async (string code, string host, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
            await Mutate(code, db, hub, ct, state =>
            {
                if (!state.HostEquals(host)) throw new AuctionRuleException("Only the host can finish the auction.");
                if (state.Status != "live") throw new AuctionRuleException("Only a live auction can be finished.");
                if (state.HighestBidTeamId is not null) throw new AuctionRuleException("Settle the current live bid before finishing.");
                var champion = state.Teams.OrderByDescending(t => SquadRating(state, t)).First();
                state = state with { Status = "completed", BidDeadline = null, NextAiActionAt = null, ChampionTeamId = champion.Id, LastResult = $"Auction ended by the host. {champion.Name} leads the squad ratings." };
                AddActivity(state, "completed", host, "Finished the auction.");
                Working[code.ToUpperInvariant()] = state;
            }));

        app.MapPost("/api/auction/rooms/{code}/simulate", async (string code, string host, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
        {
            return await Mutate(code, db, hub, ct, state =>
            {
                if (!state.HostEquals(host)) throw new AuctionRuleException("Only the room host can simulate the remaining auction.");
                if (state.Status != "live") throw new AuctionRuleException("Only a live auction can be simulated.");
                if (state.IsPaused) throw new AuctionRuleException("Resume the auction before simulating the remaining lots.");

                var simulatedLots = 0;
                while (state.Status == "live" && state.CurrentPlayerIndex < (state.AuctionLotCount > 0 ? state.AuctionLotCount : state.Players.Count))
                {
                    var now = DateTimeOffset.UtcNow;
                    var player = state.Players[state.CurrentPlayerIndex];
                    state = state with { CurrentBid = 0, HighestBidTeamId = null, RtmWindowOpen = false, RtmDeadline = null };
                    for (var round = 0; round < 6; round++)
                    {
                        var nextBid = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid, state.Currency);
                        var minimumRoster = state.MinimumSquad > 0 ? state.MinimumSquad : (state.Format == "sprint5" ? 5 : 11);
                        var candidates = state.Teams
                            .Where(team => team.Id != state.HighestBidTeamId
                                && team.Purse >= nextBid + Math.Max(0, minimumRoster - (team.Squad.Count + 1)) * 50m
                                && team.Squad.Count < state.SquadLimit
                                && (!IsOverseas(player) || team.OverseasCount < state.OverseasLimit))
                            .Select(team => new { Team = team, Interest = AiInterest(state, team, player) })
                            .Where(candidate => candidate.Interest > 42)
                            .OrderByDescending(candidate => candidate.Interest)
                            .ToList();
                        var chosen = candidates.FirstOrDefault(candidate => Random.Shared.Next(100) < Math.Clamp(candidate.Interest - 22, 5, 82));
                        if (chosen is null) break;
                        state.BidHistory.Add(new AuctionBid(chosen.Team.Id, chosen.Team.Name, "Auction Simulator", nextBid, now) { PlayerId = player.Id });
                        state = state with { CurrentBid = nextBid, HighestBidTeamId = chosen.Team.Id };
                        AddActivity(state, "simulated_bid", chosen.Team.Name, $"Simulated bid {MoneyLabel(state, nextBid)} for {player.Name}.");
                    }
                    if (state.HighestBidTeamId is not null && !string.IsNullOrWhiteSpace(player.RtmTeamId))
                    {
                        var originalIndex = state.Teams.FindIndex(team => team.Id == player.RtmTeamId);
                        if (originalIndex >= 0)
                        {
                            var original = state.Teams[originalIndex];
                            var matchInterest = AiInterest(state, original, player);
                            if (original.Id != state.HighestBidTeamId && original.RtmRemaining > 0
                                && original.Purse >= state.CurrentBid && matchInterest > 55
                                && Random.Shared.Next(100) < Math.Clamp(matchInterest - 35, 5, 75))
                            {
                                state.Teams[originalIndex] = original with { RtmRemaining = original.RtmRemaining - 1 };
                                state = state with { HighestBidTeamId = original.Id };
                                AddActivity(state, "rtm_used", original.Name, $"AI franchise matched {MoneyLabel(state, state.CurrentBid)} for {player.Name} using RTM.");
                            }
                        }
                    }
                    state = SettleAndMove(state, now);
                    simulatedLots++;
                }
                AddActivity(state, "simulation_completed", host, $"Fast-forwarded {simulatedLots} remaining player lots using franchise AI.");
                Working[code.ToUpperInvariant()] = state;
            });
        });
        app.MapPost("/api/auction/rooms/{code}/trades", async (string code, AuctionTradeRequest request, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
            await Mutate(code, db, hub, ct, state =>
            {
                if (state.Status != "completed") throw new AuctionRuleException("Squad trades open after the auction is complete.");
                var participant = request.Participant?.Trim() ?? "";
                var offeringTeam = state.Teams.FirstOrDefault(t => t.Owner.Equals(participant, StringComparison.OrdinalIgnoreCase));
                var receivingTeam = state.Teams.FirstOrDefault(t => t.Id == request.TargetTeamId);
                if (offeringTeam is null || receivingTeam is null || offeringTeam.Id == receivingTeam.Id) throw new AuctionRuleException("Choose your franchise and a different target franchise.");
                if (receivingTeam.Owner == "AI Franchise") throw new AuctionRuleException("Trades can only be proposed to a human-managed franchise.");
                var offered = (request.OfferPlayerIds ?? []).Distinct().ToList();
                var requested = (request.RequestPlayerIds ?? []).Distinct().ToList();
                if (offered.Count + requested.Count == 0) throw new AuctionRuleException("Select at least one player to exchange.");
                if (offered.Any(id => !offeringTeam.Squad.Contains(id)) || requested.Any(id => !receivingTeam.Squad.Contains(id)))
                    throw new AuctionRuleException("Every selected player must belong to the correct franchise.");
                if (state.Trades.Any(t => t.Status == "pending" && (t.FromTeamId == offeringTeam.Id || t.ToTeamId == offeringTeam.Id || t.FromTeamId == receivingTeam.Id || t.ToTeamId == receivingTeam.Id)))
                    throw new AuctionRuleException("One of these franchises already has a pending trade.");
                var now = DateTimeOffset.UtcNow;
                state.Trades.Add(new AuctionTrade(Guid.NewGuid().ToString("N"), offeringTeam.Id, receivingTeam.Id, offered, requested, "pending", participant, now, now));
                AddActivity(state, "trade_proposed", participant, $"Proposed a squad trade with {receivingTeam.Name}.");
                Working[code.ToUpperInvariant()] = state;
            }));

        app.MapPost("/api/auction/rooms/{code}/trades/{tradeId}/respond", async (string code, string tradeId, AuctionTradeResponse request, AuctionDb db, IHubContext<AuctionHub> hub, CancellationToken ct) =>
            await Mutate(code, db, hub, ct, state =>
            {
                var index = state.Trades.FindIndex(t => t.Id == tradeId && t.Status == "pending");
                if (index < 0) throw new AuctionRuleException("Pending trade not found.");
                var trade = state.Trades[index];
                var target = state.Teams.First(t => t.Id == trade.ToTeamId);
                var participant = request.Participant?.Trim() ?? "";
                if (!target.Owner.Equals(participant, StringComparison.OrdinalIgnoreCase))
                    throw new AuctionRuleException("Only the receiving franchise manager can respond.");
                var now = DateTimeOffset.UtcNow;
                if (!request.Accept)
                {
                    state.Trades[index] = trade with { Status = "rejected", UpdatedAt = now };
                    AddActivity(state, "trade_rejected", participant, "Rejected a squad trade.");
                }
                else
                {
                    var fromIndex = state.Teams.FindIndex(t => t.Id == trade.FromTeamId);
                    var toIndex = state.Teams.FindIndex(t => t.Id == trade.ToTeamId);
                    var offeringTeam = state.Teams[fromIndex];
                    var receivingTeam = state.Teams[toIndex];
                    var fromSquad = offeringTeam.Squad.Except(trade.OfferedPlayerIds).Concat(trade.RequestedPlayerIds).ToList();
                    var toSquad = receivingTeam.Squad.Except(trade.RequestedPlayerIds).Concat(trade.OfferedPlayerIds).ToList();
                    if (fromSquad.Count > state.SquadLimit || toSquad.Count > state.SquadLimit)
                        throw new AuctionRuleException("This trade would exceed a squad limit.");
                    var fromOverseas = fromSquad.Count(id => IsOverseas(state.Players.First(p => p.Id == id)));
                    var toOverseas = toSquad.Count(id => IsOverseas(state.Players.First(p => p.Id == id)));
                    if (fromOverseas > state.OverseasLimit || toOverseas > state.OverseasLimit)
                        throw new AuctionRuleException("This trade would exceed an overseas-player limit.");
                    state.Teams[fromIndex] = offeringTeam with { Squad = fromSquad, OverseasCount = fromOverseas };
                    state.Teams[toIndex] = receivingTeam with { Squad = toSquad, OverseasCount = toOverseas };
                    state.Trades[index] = trade with { Status = "accepted", UpdatedAt = now };
                    AddActivity(state, "trade_accepted", participant, $"Accepted a squad trade with {offeringTeam.Name}.");
                }
                Working[code.ToUpperInvariant()] = state;
            }));

        app.MapPost("/api/auction/rooms/{code}/scout-report/ai", async (string code, string host, AuctionDb db, IHttpClientFactory clients, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            if (room is null) return (IResult)Results.NotFound(new { detail = "Auction room not found." });
            var state = Read(room);
            if (!state.HostEquals(host)) return Results.Forbid();
            if (state.Status != "completed") return Results.Conflict(new { detail = "AI Scout is available after the auction is complete." });
            var apiKey = Environment.GetEnvironmentVariable("GROQ_API_KEY");
            if (string.IsNullOrWhiteSpace(apiKey))
                return Results.Problem("AI Scout is not configured yet. Add GROQ_API_KEY as a server-side secret; the local scout report remains available.", statusCode: 503);
            var now = DateTimeOffset.UtcNow;
            if (ScoutCooldowns.TryGetValue(code.ToUpperInvariant(), out var last) && now - last < TimeSpan.FromSeconds(60))
                return Results.Conflict(new { detail = "AI Scout has a 60-second room cooldown. Please try again shortly." });
            ScoutCooldowns[code.ToUpperInvariant()] = now;

            var input = state.Teams.Select(team => new
            {
                team_id = team.Id, team = team.Name, owner = team.Owner,
                purse_remaining_lakh = team.Purse, overseas_count = team.OverseasCount,
                players = state.Players.Where(player => team.Squad.Contains(player.Id))
                    .Select(player => new { player.Name, player.Role, player.Country, player.Rating, base_price_lakh = player.BasePrice })
            }).ToList();
            var model = Environment.GetEnvironmentVariable("GROQ_MODEL") ?? "qwen/qwen3.8-27b";
            var payload = new
            {
                model,
                messages = new[]
                {
                    new { role = "system", content = "You are a professional cricket franchise scouting analyst. Evaluate only the supplied auction squad data. Do not invent player statistics, performances, injuries, or facts. Return a JSON object with a reports array; each report must include team_id, rating (0-100), grade, strengths (array of short strings), weaknesses (array of short strings), and verdict (one concise paragraph). Compare role balance, wicketkeeping, pace, spin, all-round depth, overseas balance, squad completeness, and remaining purse. Clearly state uncertainty where a squad is incomplete." },
                    new { role = "user", content = JsonSerializer.Serialize(new { format = state.Format, squad_limit = state.SquadLimit, overseas_limit = state.OverseasLimit, teams = input }) }
                },
                response_format = new { type = "json_object" },
                temperature = 0.2,
                max_completion_tokens = 1600
            };
            try
            {
                var client = clients.CreateClient("groq");
                using var request = new HttpRequestMessage(HttpMethod.Post, "chat/completions");
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + apiKey);
                request.Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request, ct);
                if (!response.IsSuccessStatusCode)
                {
                    ScoutCooldowns.TryRemove(code.ToUpperInvariant(), out _);
                    return Results.Problem("Groq AI Scout returned an error. The local scout report is still available.", statusCode: 502);
                }
                using var provider = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                var content = provider.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
                using var analysis = JsonDocument.Parse(content ?? "{}");
                return Results.Ok(new { provider = "Groq", model, generated_at = DateTimeOffset.UtcNow, analysis = analysis.RootElement.Clone() });
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                ScoutCooldowns.TryRemove(code.ToUpperInvariant(), out _);
                return Results.Problem("AI Scout could not complete this analysis. Try again later.", statusCode: 502);
            }
        });

        app.MapGet("/api/auction/rooms/{code}/scout-report", async (string code, AuctionDb db, CancellationToken ct) =>
        {
            var room = await db.Rooms.FindAsync([code.ToUpperInvariant()], ct);
            if (room is null) return Results.NotFound(new { detail = "Auction room not found." });
            var state = Read(room);
            var reports = state.Teams.Select(team =>
            {
                var squad = state.Players.Where(p => team.Squad.Contains(p.Id)).ToList();
                var counts = squad.GroupBy(p => p.Role).ToDictionary(g => g.Key, g => g.Count());
                var average = squad.Count == 0 ? 0 : squad.Average(p => p.Rating);
                var required = state.MinimumSquad > 0 ? state.MinimumSquad : (state.Format == "sprint5" ? 5 : 11);
                var roleScore = state.Format == "sprint5"
                    ? Math.Min(100, (counts.GetValueOrDefault("Batter") * 12) + (counts.GetValueOrDefault("All-rounder") * 16) + (counts.GetValueOrDefault("Fast bowler") * 16) + (counts.GetValueOrDefault("Spinner") * 12) + (counts.GetValueOrDefault("Wicketkeeper") * 12))
                    : Math.Min(100, (Math.Min(5, counts.GetValueOrDefault("Batter")) * 10) + (Math.Min(1, counts.GetValueOrDefault("Wicketkeeper")) * 12) + (Math.Min(3, counts.GetValueOrDefault("All-rounder")) * 8) + (Math.Min(4, counts.GetValueOrDefault("Fast bowler")) * 7) + (Math.Min(2, counts.GetValueOrDefault("Spinner")) * 7));
                var completion = Math.Min(1, squad.Count / (double)required);
                var score = squad.Count == 0 ? 0 : (int)Math.Round((average * .62 + roleScore * .28 + Math.Min(100, completion * 100) * .10) * completion);
                var grade = score >= 92 ? "A+" : score >= 86 ? "A" : score >= 80 ? "B+" : score >= 72 ? "B" : score >= 60 ? "C" : "D";
                var gaps = new List<string>();
                if (state.Format != "sprint5")
                {
                    if (counts.GetValueOrDefault("Batter") < 4) gaps.Add("top-order batting");
                    if (counts.GetValueOrDefault("Wicketkeeper") == 0) gaps.Add("a wicketkeeper");
                    if (counts.GetValueOrDefault("Fast bowler") < 3) gaps.Add("pace depth");
                    if (counts.GetValueOrDefault("Spinner") < 1) gaps.Add("spin coverage");
                    if (counts.GetValueOrDefault("All-rounder") < 2) gaps.Add("all-round options");
                }
                var verdict = squad.Count < required ? $"Incomplete squad: {squad.Count}/{required} players." :
                    gaps.Count > 0 ? "Priority improvements: " + string.Join(", ", gaps) + "." :
                    score >= 86 ? "Strong, balanced squad with high-impact options." : "Competitive base; improve role depth and overall quality.";
                return new
                {
                    team_id = team.Id, team = team.Name, owner = team.Owner, rating = score, grade,
                    verdict, squad_size = squad.Count, required_players = required,
                    average_player_rating = Math.Round(average, 1), role_balance_score = roleScore,
                    purse_remaining = team.Purse, overseas = team.OverseasCount, role_counts = counts,
                    players = squad.Select(p => new { p.Id, p.Name, p.Role, p.Country, p.Rating, p.BasePrice })
                };
            }).OrderByDescending(x => x.rating).ToList();
            return Results.Ok(new { engine = "StumpScore Scout Engine", format = state.Format, champion = reports.FirstOrDefault()?.team, reports });
        });
    }

    private static void AddActivity(AuctionState state, string type, string actor, string summary)
    {
        state.Activity.Add(new AuctionActivity(Guid.NewGuid().ToString("N"), type, actor, summary, DateTimeOffset.UtcNow));
        if (state.Activity.Count > 200) state.Activity.RemoveRange(0, state.Activity.Count - 200);
    }

    private static AuctionState SettleOrOpenRtm(AuctionState state, DateTimeOffset now)
    {
        if (state.RtmWindowOpen)
        {
            if (state.RtmDeadline > now) return state;
            state = state with { RtmWindowOpen = false, RtmDeadline = null };
            return SettleAndMove(state, now);
        }
        if (state.HighestBidTeamId is not null)
        {
            var player = CurrentPlayer(state);
            if (player.RtmTeamId is not null && player.RtmTeamId != state.HighestBidTeamId)
            {
                var original = state.Teams.FirstOrDefault(team => team.Id == player.RtmTeamId);
                if (original is not null && original.RtmRemaining > 0 && original.Purse >= state.CurrentBid
                    && original.Squad.Count < state.SquadLimit
                    && (!IsOverseas(player) || original.OverseasCount < state.OverseasLimit))
                {
                    if (original.Owner == "AI Franchise" && AiInterest(state, original, player) >= 60 && Random.Shared.Next(100) < 65)
                    {
                        var originalIndex = state.Teams.FindIndex(team => team.Id == original.Id);
                        state.Teams[originalIndex] = original with { RtmRemaining = original.RtmRemaining - 1 };
                        state = state with { HighestBidTeamId = original.Id };
                        AddActivity(state, "rtm_used", original.Name, $"AI franchise matched {MoneyLabel(state, state.CurrentBid)} for {player.Name} using RTM.");
                        return SettleAndMove(state, now);
                    }
                    var deadline = now.AddSeconds(8);
                    state = state with
                    {
                        RtmWindowOpen = true,
                        RtmDeadline = deadline,
                        BidDeadline = deadline,
                        NextAiActionAt = null,
                        LastResult = $"RTM window open: {original.Name} can match {MoneyLabel(state, state.CurrentBid)} for {player.Name}."
                    };
                    AddActivity(state, "rtm_window", original.Name, $"Right to Match opened for {player.Name}.");
                    return state;
                }
            }
        }
        return SettleAndMove(state, now);
    }

    private static AuctionState SettleAndMove(AuctionState state, DateTimeOffset now, bool forceUnsold = false)
    {
        var player = CurrentPlayer(state);
        if (!forceUnsold && state.HighestBidTeamId is not null)
        {
            var index = state.Teams.FindIndex(t => t.Id == state.HighestBidTeamId);
            if (index >= 0)
            {
                var team = state.Teams[index];
                state.Teams[index] = team with
                {
                    Purse = team.Purse - state.CurrentBid,
                    Squad = [.. team.Squad, player.Id],
                    OverseasCount = team.OverseasCount + (IsOverseas(player) ? 1 : 0)
                };
                state.SoldPlayerIds.Add(player.Id);
                state = state with { LastResult = $"{player.Name} SOLD to {team.Name} for {MoneyLabel(state, state.CurrentBid)}." };
                AddActivity(state, "sold", team.Name, $"{player.Name} sold for {MoneyLabel(state, state.CurrentBid)}.");
            }
        }
        else
        {
            state.UnsoldPlayerIds.Add(player.Id);
            state = state with { LastResult = $"{player.Name} went UNSOLD." };
            AddActivity(state, "unsold", "Auction", $"{player.Name} went unsold.");
        }

        var next = state.CurrentPlayerIndex + 1;
        if (next >= LotCount(state))
        {
            var champion = state.Teams.OrderByDescending(t => SquadRating(state, t)).First();
            state = state with { Status = "completed", CurrentBid = 0, HighestBidTeamId = null, BidDeadline = null, NextAiActionAt = null, RtmWindowOpen = false, RtmDeadline = null, ChampionTeamId = champion.Id, LastResult = $"Auction complete. {champion.Name} leads the squad ratings." };
            AddActivity(state, "completed", "Auction", $"Auction completed. {champion.Name} leads the squad ratings.");
        }
        else
        {
            state = state with
            {
                CurrentPlayerIndex = next, CurrentBid = 0, HighestBidTeamId = null, RtmWindowOpen = false, RtmDeadline = null,
                BidDeadline = now.AddSeconds(state.BidTimerSeconds),
                NextAiActionAt = state.AutoFillBots ? now.AddSeconds(Random.Shared.Next(4, 9)) : null,
                PassVotes = new Dictionary<string, List<string>>()
            };
        }
        return state;
    }

    internal static async Task ProcessTickAsync(AuctionDb db, IHubContext<AuctionHub> hub, string code, CancellationToken ct)
    {
        var key = code.ToUpperInvariant();
        var gate = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var room = await db.Rooms.FindAsync([key], ct);
            if (room is null || room.Status != "live") return;
            var state = Read(room);
            if (state.IsPaused) return;
            var now = DateTimeOffset.UtcNow;
            var changed = false;

            if (state.BidDeadline is { } deadline && deadline <= now)
            {
                state = SettleOrOpenRtm(state, now);
                changed = true;
            }
            else if (state.AutoFillBots && state.NextAiActionAt is { } aiAt && aiAt <= now && state.Status == "live")
            {
                var player = CurrentPlayer(state);
                var minimum = state.CurrentBid == 0 ? player.BasePrice : state.CurrentBid + Increment(state.CurrentBid, state.Currency);
                var minimumRoster = state.MinimumSquad > 0 ? state.MinimumSquad : (state.Format == "sprint5" ? 5 : 11);
                var candidates = state.Teams
                    .Where(t => t.Owner == "AI Franchise" && t.Id != state.HighestBidTeamId &&
                        t.Purse >= minimum + Math.Max(0, minimumRoster - (t.Squad.Count + 1)) * 50m &&
                        t.Squad.Count < state.SquadLimit &&
                        (!IsOverseas(player) || t.OverseasCount < state.OverseasLimit))
                    .Select(t => new { Team = t, Interest = AiInterest(state, t, player) })
                    .OrderByDescending(x => x.Interest).ToList();
                var chosen = candidates.FirstOrDefault(x => x.Interest > 38 && Random.Shared.Next(100) < Math.Clamp(x.Interest - 18, 5, 88));
                if (chosen is not null)
                {
                    state.BidHistory.Add(new AuctionBid(chosen.Team.Id, chosen.Team.Name, "AI Franchise", minimum, now) { PlayerId = player.Id });
                    state = state with
                    {
                        CurrentBid = minimum, HighestBidTeamId = chosen.Team.Id,
                        BidDeadline = now.AddSeconds(state.BidTimerSeconds),
                        NextAiActionAt = now.AddSeconds(Random.Shared.Next(4, 9)),
                        LastResult = $"{chosen.Team.Name} bids {MoneyLabel(state, minimum)} for {player.Name}."
                    };
                    AddActivity(state, "ai_bid", chosen.Team.Name, $"Bid {MoneyLabel(state, minimum)} for {player.Name}.");
                }
                else state = state with { NextAiActionAt = now.AddSeconds(Random.Shared.Next(3, 7)) };
                changed = true;
            }

            if (!changed) return;
            room.StateJson = JsonSerializer.Serialize(state, Json);
            room.Status = state.Status;
            room.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await hub.Clients.Group(key).SendAsync("AuctionUpdated", state, ct);
        }
        finally { gate.Release(); }
    }
}

public sealed class AuctionTickerService(IServiceScopeFactory scopeFactory, IHubContext<AuctionHub> hub) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AuctionDb>();
                var liveRooms = await db.Rooms.AsNoTracking().Where(x => x.Status == "live").Select(x => x.Code).ToListAsync(stoppingToken);
                foreach (var code in liveRooms)
                    await AuctionModule.ProcessTickAsync(db, hub, code, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch { await Task.Delay(1000, stoppingToken); }
        }
    }
}
