import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";

const js = readFileSync(new URL("../StumpScore.Api/wwwroot/auction.js", import.meta.url), "utf8");
const html = readFileSync(new URL("../StumpScore.Api/wwwroot/auction.html", import.meta.url), "utf8");
const appJs = readFileSync(new URL("../StumpScore.Api/wwwroot/app.js", import.meta.url), "utf8");
const auctionApi = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");

test("create and join forms have submit handlers", () => {
  assert.match(html, /id="create-room"/);
  assert.match(html, /id="join-room"/);
  assert.match(js, /\$\("#create-room"\)\.addEventListener\("submit"/);
  assert.match(js, /\$\("#join-room"\)\.addEventListener\("submit"/);
});

test("live auction controls are wired", () => {
  for (const id of ["start-auction","place-bid","advance","skip-player","pass-vote","pause-auction","resume-auction"]) {
    assert.match(html, new RegExp('id="' + id + '"'));
    assert.match(js, new RegExp('\\$\\("#' + id + '"\\)\\.addEventListener\\("click"'));
  }
});

test("chat and franchise trading controls are wired", () => {
  assert.match(js, /\$\("#chat-form"\)\.addEventListener\("submit"/);
  assert.match(js, /\$\("#propose-trade"\)\.addEventListener\("click"/);
  assert.ok(js.includes('"/trades/"+button.dataset.trade+"/respond"'));
});

test("result downloads and invite sharing are wired", () => {
  assert.match(js, /\$\("#export-results"\)\.addEventListener\("click"/);
  assert.match(js, /\$\("#poster-export"\)\.addEventListener\("click"/);
  assert.match(js, /\$\("#copy-code"\)\.addEventListener\("click"/);
});

test("AI scout action is wired", () => {
  assert.match(js, /\$\("#run-ai-scout"\)\.addEventListener\("click"/);
  assert.match(js, /scout-report\/ai/);
});

test("local scoring requires a private scoring token", () => {
  assert.match(appJs, /scoring_token/);
  assert.match(appJs, /X-Scoring-Token/);
  assert.match(appJs, /Read-only scorecard/);
});

test("auction requests use the API snake-case contract", () => {
  assert.match(js, /team_count:/);
  assert.match(js, /team_id:teamId/);
  assert.match(js, /offer_player_ids:/);
  assert.match(js, /request_player_ids:/);
});


test("auction currency is entered and displayed in crore while API values stay in lakh", () => {
  assert.match(html, /Team purse \(₹ crore\)/);
  assert.match(html, /Your bid \(₹ crore\)/);
  assert.match(js, /Number\(value \|\| 0\) \/ 100/);
  assert.match(js, /purse:Math\.round\(Number\(form\.get\("purse"\) \|\| 120\) \* 100\)/);
  assert.match(js, /Number\(\$\("#bid-amount"\)\.value\) \* currencyScale\(\)/);
});


test("auction player pool is sourced from real Sportmonks records, never generated fiction", () => {
  const catalog = readFileSync(new URL("../StumpScore.Api/AuctionPlayerCatalog.cs", import.meta.url), "utf8");
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  assert.match(catalog, /players\?api_token=/);
  assert.match(catalog, /countries\?api_token=/);
  assert.match(catalog, /image_path/);
  assert.match(catalog, /country_id/);
  assert.match(module, /AuctionPlayerCatalog\.GetAsync/);
  assert.doesNotMatch(module, /sim\d\{3\}|firstNames|surnames/);
  assert.match(html, /Historical IPL auctions require a complete, verified season-specific player pool and retained-franchise snapshot/);
  assert.match(js, /playerPortrait/);
  assert.match(js, /cdn\.sportmonks\.com/);
});


test("worldwide player browser is paginated and each room receives a bounded real-player shortlist", () => {
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  assert.match(module, /pageSize = 60/);
  assert.match(module, /has_more = page \* pageSize < total/);
  assert.match(module, /Take\(400\)/);
  assert.match(js, /page_size/);
  assert.match(js, /load-more-players/);
  assert.match(html, /id="load-more-players"/);
});


test("Sportmonks player token URLs are excluded from informational HTTP logs", () => {
  const program = readFileSync(new URL("../StumpScore.Api/Program.cs", import.meta.url), "utf8");
  assert.match(program, /HttpClient\.sportmonks-catalog", LogLevel\.Warning/);
});


test("IPL historical archive and season selector cover every season from 2008 through 2027", () => {
  const rules = readFileSync(new URL("../StumpScore.Api/IplAuctionHistory.cs", import.meta.url), "utf8");
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  const data = readFileSync(new URL("../StumpScore.Api/wwwroot/data/ipl-auction-history.json", import.meta.url), "utf8");
  for (let season = 2008; season <= 2027; season++) {
    assert.match(rules, new RegExp("new\\(" + season + ","));
    assert.match(html, new RegExp('<option value="' + season + '">IPL ' + season));
  }
  assert.match(module, /\/api\/auction\/ipl\/seasons/);
  assert.match(module, /\/api\/auction\/ipl\/history/);
  assert.match(module, /IplSeason = profile\?\.Season/);
  assert.match(module, /Currency = currency/);
  assert.match(js, /applyIplSeason/);
  assert.match(js, /loadIplHistory/);
  assert.match(data, /"season":"2027"/);
  assert.match(data, /"season":"2018"/);
});

test("historical IPL profile uses correct franchise count, currency and purse presets", () => {
  const rules = readFileSync(new URL("../StumpScore.Api/IplAuctionHistory.cs", import.meta.url), "utf8");
  assert.match(rules, /new\(2008,"initial","USD",5000,8/);
  assert.match(rules, /new\(2011,"mega","USD",9000,10/);
  assert.match(rules, /new\(2014,"mega","INR",6000,8/);
  assert.match(rules, /new\(2022,"mega","INR",9000,10/);
  assert.match(rules, /new\(2025,"mega","INR",12000,10/);
  assert.match(rules, /new\(2027,"mini","INR",13000,10/);
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  assert.match(module, /IplAuctionHistory.TeamNames\(profile\?\.Season\)/);
});

test("IPL auction data attribution is present", () => {
  const attribution = readFileSync(new URL("../IPL-AUCTION-DATA-ATTRIBUTION.md", import.meta.url), "utf8");
  assert.match(attribution, /CC BY 4.0/);
  assert.match(attribution, /iplt20players.com/);
});


test("historical auction engine requires a complete verified entrant pool and franchise roster", () => {
  const seed = readFileSync(new URL("../StumpScore.Api/IplAuctionSeedBuilder.cs", import.meta.url), "utf8");
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  const advanced = readFileSync(new URL("../StumpScore.Api/AuctionAdvancedModule.cs", import.meta.url), "utf8");
  assert.match(seed, /auction_pools/);
  assert.match(seed, /completeness.*complete/);
  assert.match(seed, /entrants/);
  assert.match(seed, /retainedRows/);
  assert.match(seed, /providerByName/);
  assert.match(seed, /player_key/);
  assert.match(seed, /season-local/);
  assert.match(seed, /basePrice <= 0/);
  assert.match(module, /AuctionLotCount = auctionLots.Count/);
  assert.match(module, /IplAuctionSeedBuilder.Build/);
  assert.match(module, /SettleOrOpenRtm\(state/);
  assert.match(advanced, /LotCount\(state\)/);
});

test("historical franchise purse overrides and retention metadata are included", () => {
  const rules = readFileSync(new URL("../StumpScore.Api/IplAuctionHistory.cs", import.meta.url), "utf8");
  assert.match(rules, /TeamPurseUnits/);
  assert.match(rules, /AvailableAuctionSlots = 66/);
  assert.match(rules, /CombinedRemainingPurseUnits = 29795/);
  assert.match(rules, /RetainedPlayersCount = 184/);
});


test("historical IPL Right-to-Match is team-bound, token-protected and time-limited", () => {
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  const advanced = readFileSync(new URL("../StumpScore.Api/AuctionAdvancedModule.cs", import.meta.url), "utf8");
  const seed = readFileSync(new URL("../StumpScore.Api/IplAuctionSeedBuilder.cs", import.meta.url), "utf8");
  assert.match(module, /MapPost\("\/api\/auction\/rooms\/\{code\}\/rtm"/);
  assert.match(module, /X-Auction-Participant-Token/);
  assert.match(module, /AccessTokens\.AsNoTracking\(\)/);
  assert.match(module, /state\.RtmWindowOpen/);
  assert.match(advanced, /SettleOrOpenRtm/);
  assert.match(advanced, /AddSeconds\(8\)/);
  assert.match(seed, /team_name/);
  assert.match(seed, /RtmRemaining = rtm/);
  assert.match(js, /exercise-rtm/);
  assert.match(js, /state\.rtm_window_open/);
});


test("pre-2018 IPL archive shows sourced franchise spend and links to complete sale pages", () => {
  const rules = readFileSync(new URL("../StumpScore.Api/IplAuctionHistory.cs", import.meta.url), "utf8");
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  assert.match(rules, /HistoricalArchiveUrl/);
  assert.match(rules, /TeamSpending/);
  assert.match(rules, /new\("Deccan Chargers",11,5880,"Andrew Symonds",1350\)/);
  assert.match(rules, /fineleg\.app\/almanack\/auctions\/2017/);
  assert.match(module, /complete, season-specific auction entrant pool and pre-auction franchise roster/);
  assert.match(module, /will not substitute current players, sold-only records, or players from another season/);
  assert.match(js, /team_spending/);
  assert.match(js, /historical_archive_url/);
});


test("2008-2017 historical sale ledgers load player-level sold records from the cited archive", () => {
  const archive = readFileSync(new URL("../StumpScore.Api/IplAuctionArchiveModule.cs", import.meta.url), "utf8");
  const program = readFileSync(new URL("../StumpScore.Api/Program.cs", import.meta.url), "utf8");
  const attribution = readFileSync(new URL("../IPL-AUCTION-DATA-ATTRIBUTION.md", import.meta.url), "utf8");
  assert.match(archive, /history\/\{season:int\}\/sales/);
  assert.match(archive, /fineleg\.app\/almanack\/auctions/);
  assert.match(archive, /ParseSales/);
  assert.match(archive, /BasePrice/);
  assert.match(archive, /SoldPrice/);
  assert.match(program, /AddHttpClient\("fineleg"/);
  assert.match(program, /IplAuctionArchiveModule\.Map\(app\)/);
  assert.match(js, /history\/" \+ season \+ "\/sales/);
  assert.match(js, /published player-by-player sale ledger/i);
  assert.match(attribution, /player-by-player published sale ledger/);
  assert.match(attribution, /does not provide a timestamped full bid transcript/);
});

test("historical auction rooms never substitute modern catalogue or sold-only rows for a complete season pool", () => {
  const seed = readFileSync(new URL("../StumpScore.Api/IplAuctionSeedBuilder.cs", import.meta.url), "utf8");
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  assert.match(seed, /auction_pools/);
  assert.match(seed, /completeness.*complete/);
  assert.match(seed, /verified/);
  assert.match(seed, /lots\.Any\(lot => retainedPlayers\.Any/);
  assert.match(module, /complete, season-specific auction entrant pool and pre-auction franchise roster/);
  assert.doesNotMatch(module, /Rules-only historical simulation/);
  assert.match(module, /AuctionPoolReady = false/);
});

test("live and completed auction screens show separate sold and unsold ledgers", () => {
  for (const id of ["sold-ledger","unsold-ledger","sold-count","unsold-count","final-sold-ledger","final-unsold-ledger"]) {
    assert.match(html, new RegExp('id="' + id + '"'));
  }
  assert.match(js, /function renderSettlementLedgers/);
  assert.match(js, /state\.sold_player_ids/);
  assert.match(js, /state\.unsold_player_ids/);
  assert.match(js, /event\?\.summary/);
  assert.match(js, /renderSettlementLedgers\(next\.status === "completed"\)/);
});
test("auction stage has a broadcast presentation and clearly labels simulated bidding", () => {
  assert.match(html, /class="stage-broadcast"/);
  assert.match(html, /id="stage-lot-type"/);
  assert.match(html, /id="stage-season"/);
  assert.match(js, /HISTORICAL PLAYER LOT · SIMULATED BIDDING/);
  assert.match(js, /CUSTOM STUMPSCORE AUCTION/);
  assert.match(js, /classList\.toggle\("urgent"/);
});

test("Auction Arena prioritizes the auction game instead of rendering a sold/unsold archive browser", () => {
  assert.doesNotMatch(html, /id="ipl-history"/);
  assert.match(html, /id="ipl-season"/);
  assert.match(html, /id="player-card"/);
  assert.match(js, /loadIplProfiles\(\);/);
  assert.doesNotMatch(js, /loadIplHistory\(\);/);
});

test("auction export exposes per-player sold and unsold settlement results", () => {
  assert.match(auctionApi, /sold_players\s*=\s*state\.SoldPlayerIds\.Select/);
  assert.match(auctionApi, /winning_franchise\s*=\s*settlement\?\.Actor/);
  assert.match(auctionApi, /final_price\s*=\s*settlement/);
  assert.match(auctionApi, /unsold_players\s*=\s*state\.UnsoldPlayerIds\.Select/);
});


test("host can fast-forward the remaining auction and exports keep bids linked to players", () => {
  const advanced = readFileSync(new URL("../StumpScore.Api/AuctionAdvancedModule.cs", import.meta.url), "utf8");
  assert.match(html, /id="simulate-remaining"/);
  assert.match(js, /simulate-remaining/);
  assert.match(js, /\/simulate\?host=/);
  assert.match(advanced, /MapPost\("\/api\/auction\/rooms\/\{code\}\/simulate"/);
  assert.match(advanced, /SettleAndMove\(state, now\)/);
  assert.match(advanced, /state = state with \{ RtmWindowOpen = false, RtmDeadline = null \};/);
  assert.match(advanced, /AI franchise matched .* using RTM/);
  assert.match(advanced, /minimum, now\) \{ PlayerId = player\.Id \}/);
  assert.match(auctionApi, /PlayerId \{ get; init; \}/);
  assert.match(auctionApi, /bid\.PlayerId/);
  assert.match(auctionApi, /player = bid\.PlayerId/);
});


test("auction host can select a valid franchise before creating a room", () => {
  assert.match(html, /name="franchise" id="franchise-choice"/);
  assert.match(js, /franchise:String\(form\.get\("franchise"\)/);
  assert.match(js, /function loadFranchiseOptions/);
  assert.match(auctionApi, /MapGet\("\/api\/auction\/franchises"/);
  assert.match(auctionApi, /selectedTeamIndex/);
  assert.match(auctionApi, /request\.Franchise/);
});


test("AI franchises have distinct auction strategies and role-aware bidding", () => {
  assert.match(auctionApi, /AiStyle \{ get; init; \}/);
  assert.match(auctionApi, /aggressive.*value.*batting_first.*bowling_first.*all_rounder.*overseas_scout/);
  assert.match(auctionApi, /var styleNeed = t\.AiStyle switch/);
  assert.match(js, /team\.ai_style/);
});


test("custom and historical IPL auctions use real franchise names, never fictional substitutes", () => {
  const rules = readFileSync(new URL("../StumpScore.Api/IplAuctionHistory.cs", import.meta.url), "utf8");
  const module = readFileSync(new URL("../StumpScore.Api/AuctionModule.cs", import.meta.url), "utf8");
  assert.match(rules, /if \(season is null\) return \["Chennai Super Kings", "Delhi Capitals", "Gujarat Titans", "Kolkata Knight Riders", "Lucknow Super Giants", "Mumbai Indians", "Punjab Kings", "Rajasthan Royals", "Royal Challengers Bengaluru", "Sunrisers Hyderabad"\]/);
  assert.doesNotMatch(module, /Mumbai Mariners|Chennai Kings|Bengaluru Blazers|Kolkata Knights|Hyderabad Hawks|Delhi Dynamos|Punjab Panthers|Lucknow Lions|Ahmedabad Titans/);
  assert.match(rules, /Royal Challengers Bangalore/);
  assert.match(rules, /Royal Challengers Bengaluru/);
});


test("identical in-flight POST actions are deduplicated to prevent double-click bids", () => {
  assert.match(js, /const pendingMutations = new Map\(\)/);
  assert.match(js, /pendingMutations\.has\(key\)/);
  assert.match(js, /pendingMutations\.set\(key, request\)/);
  assert.match(js, /pendingMutations\.delete\(key\)/);
});
