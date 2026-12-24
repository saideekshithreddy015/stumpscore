const $ = selector => document.querySelector(selector);
let state = null, roomCode = null, manager = "", participantToken = "", hub = null, connectedRoom = null, timerLoop = null, serverOffsetMs = 0, playerPage = 1, playerHasMore = false, playerLoading = false, activeCurrency = "INR", iplProfiles = [];
const esc = value => String(value ?? "").replace(/[&<>"']/g, ch => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[ch]));
const money = value => activeCurrency === "USD"
  ? "$" + (Number(value || 0) / 1000).toLocaleString("en-US", {minimumFractionDigits:2, maximumFractionDigits:2}) + "m"
  : "₹" + (Number(value || 0) / 100).toLocaleString("en-IN", {minimumFractionDigits:2, maximumFractionDigits:2}) + " Cr";
const currencyScale = () => activeCurrency === "USD" ? 1000 : 100;
function increment(value) { return activeCurrency === "USD" ? (value < 500 ? 10 : value < 2000 ? 25 : 50) : (value < 100 ? 5 : value < 500 ? 10 : value < 1000 ? 20 : 25); }
// Deduplicate identical in-flight mutations. Rapid double-clicks must never
// submit the same bid, create/join request, or room action twice.
const pendingMutations = new Map();
async function api(path, method = "GET", body) {
  const verb = method.toUpperCase();
  const bodyText = body ? JSON.stringify(body) : undefined;
  const key = verb === "POST" ? path + "::" + (bodyText || "") : null;
  if (key && pendingMutations.has(key)) return pendingMutations.get(key);
  const request = (async () => {
    const headers = body ? {"Content-Type":"application/json"} : {};
    if (participantToken) headers["X-Auction-Participant-Token"] = participantToken;
    const response = await fetch(path, { method: verb, headers, body: bodyText });
    const data = await response.json().catch(() => ({}));
    if (!response.ok) throw new Error(data.detail || data.title || "Request failed");
    return data;
  })();
  if (!key) return request;
  pendingMutations.set(key, request);
  try { return await request; }
  finally { if (pendingMutations.get(key) === request) pendingMutations.delete(key); }
}

function isHost() { return !!state && state.participants?.[0]?.toLowerCase() === manager.toLowerCase(); }
function myTeam() { return state?.teams?.find(team => team.owner?.toLowerCase() === manager.toLowerCase()) || null; }
function setMessage(text) { const el = $("#auction-message"); if (el) el.textContent = text || ""; }
function renderRoom(next) {
  state = next; roomCode = next.code; activeCurrency = next.currency || "INR";
  $("#room-name").textContent = next.name;
  $("#room-code").textContent = next.code;
  $("#room-mode").textContent = (next.ipl_season ? "IPL " + next.ipl_season + " · " + (next.ipl_auction_type || "custom").toUpperCase() : "CUSTOM") + " · " + (next.mode || "").toUpperCase();
  const rulesBanner = $("#season-rule-banner");
  if (rulesBanner) rulesBanner.textContent = next.ipl_season ? "Historical rules profile: IPL " + next.ipl_season + " · " + next.currency + " · " + next.ipl_auction_type + " auction. This is a StumpScore re-enactment, not an official IPL event. " + (next.historical_roster_note || "") : "Custom StumpScore auction rules.";
  $("#room-status").textContent = next.is_paused ? "PAUSED" : (next.status || "").toUpperCase();
  $("#lobby-teams").innerHTML = next.teams.map(team => '<div class="team-chip"><b>'+esc(team.name)+'</b><small>'+esc(team.owner)+(team.owner === "AI Franchise" ? ' · AI '+esc((team.ai_style || "balanced").replaceAll("_"," ")) : '')+' · '+money(team.purse)+'</small></div>').join("");
  $("#lobby").classList.toggle("hidden", next.status !== "lobby");
  $("#start-auction").classList.toggle("hidden", !isHost());
  $("#live-auction").classList.toggle("hidden", next.status !== "live");
  $("#complete").classList.toggle("hidden", next.status !== "completed");
  if (next.status === "live") renderLive();
  renderSettlementLedgers(next.status === "completed");
  if (next.status === "completed") renderComplete();
  renderChat();
  renderActivity();
  updateTimer();
}
function showRoom(next) {
  $("#setup").classList.add("hidden");
  $("#arena").classList.remove("hidden");
  renderRoom(next);
  if (participantToken) connectHub();
}
function connectHub() {
  if (connectedRoom === roomCode && hub) return;
  if (hub) { const old = hub; hub = null; old.stop().catch(() => {}); }
  connectedRoom = roomCode;
  if (!window.signalR) { setMessage("Live connection library did not load. Refresh to reconnect."); return; }
  if (!participantToken) return;
  hub = new signalR.HubConnectionBuilder().withUrl("/hubs/auction?room=" + encodeURIComponent(roomCode), {
    accessTokenFactory: () => participantToken
  }).withAutomaticReconnect().build();
  hub.on("AuctionUpdated", next => { if (next.code === roomCode) renderRoom(next); });
  hub.onreconnected(() => { syncServerClock(); api("/api/auction/rooms/" + roomCode).then(renderRoom).catch(() => {}); });
  hub.start().then(syncServerClock).catch(() => setMessage("Live updates are reconnecting. You can still refresh the room."));
}
function playerPortrait(player, className = "player-avatar") { const image = typeof player.image_path === "string" && player.image_path.startsWith("https://cdn.sportmonks.com/") ? '<img class="'+className+'" src="'+esc(player.image_path)+'" alt="" loading="lazy" referrerpolicy="no-referrer">' : '<div class="'+className+'">'+esc(player.name.split(" ").map(part => part[0]).slice(0,2).join(""))+'</div>'; return image; }
function renderSettlementLedgers(finalView = false) {
  if (!state) return;
  const soldIds = state.sold_player_ids || [];
  const unsoldIds = state.unsold_player_ids || [];
  const events = state.activity || [];
  const rows = (ids, type) => ids.slice().reverse().map(id => {
    const player = state.players.find(item => item.id === id);
    const event = [...events].reverse().find(item => item.type === type && item.summary.toLowerCase().includes((player?.name || id).toLowerCase()));
    const summary = event?.summary || (type === "sold" ? "Sold — final price recorded in auction activity." : "Passed without a winning bid.");
    const team = type === "sold" ? (event?.actor || "Winning franchise") : "No winning franchise";
    return '<div class="settlement-row"><span><b>'+esc(player?.name || id)+'</b><small>'+esc(team)+'</small></span><strong class="'+(type === "sold" ? "sold-price" : "unsold-price")+'">'+esc(summary.replace((player?.name || id)+" ", ""))+'</strong></div>';
  }).join("") || '<p class="hint">'+(type === "sold" ? "No players sold yet." : "No players unsold yet.")+'</p>';
  const sold = rows(soldIds, "sold"), unsold = rows(unsoldIds, "unsold");
  for (const [id,value] of [["sold-ledger",sold],["unsold-ledger",unsold],["final-sold-ledger",sold],["final-unsold-ledger",unsold]]) {
    const element = document.getElementById(id); if (element) element.innerHTML = value;
  }
  for (const [id,value] of [["sold-count",soldIds.length+" SOLD"],["unsold-count",unsoldIds.length+" UNSOLD"],["final-sold-count",soldIds.length+" SOLD"],["final-unsold-count",unsoldIds.length+" UNSOLD"]]) {
    const element = document.getElementById(id); if (element) element.textContent = value;
  }
}
function renderLive() {
  const player = state.players[state.current_player_index];
  if (!player) return;
  $("#player-number").textContent = "LOT " + String(state.current_player_index + 1).padStart(2, "0") + " / " + (state.auction_lot_count || state.players.length);
  const stageSeason = $("#stage-season");
  const stageType = $("#stage-lot-type");
  if (stageSeason) stageSeason.textContent = state.ipl_season ? "IPL " + state.ipl_season + " · " + (state.ipl_auction_type || "AUCTION").toUpperCase() : "CUSTOM STUMPSCORE AUCTION";
  if (stageType) stageType.textContent = state.ipl_season ? "HISTORICAL PLAYER LOT · SIMULATED BIDDING" : "PLAYER LOT · SIMULATED BIDDING";
  $("#player-card").innerHTML = '<div class="eyebrow">REAL PLAYER PROFILE · '+esc(player.country.toUpperCase())+'</div>'+playerPortrait(player)+'<h2>'+esc(player.name)+'</h2><p>'+esc(player.role)+' · '+esc(player.batting_style)+' batter · '+esc(player.bowling_style)+' bowling</p><div class="player-tags"><span>GAME BASE '+money(player.base_price)+'</span><span>GAME SCOUT SCORE '+player.rating+'/100</span><span>'+esc(player.country)+'</span><span>'+(player.country === "India" ? "DOMESTIC" : "OVERSEAS")+'</span></div>';
  $("#bid-label").childNodes[0].textContent = activeCurrency === "USD" ? "Your bid (USD million)" : "Your bid (₹ crore)";
  $("#current-bid").innerHTML = money(state.current_bid).replace(" Cr", " <small>Cr</small>").replace("m", " <small>m</small>");
  const leader = state.teams.find(team => team.id === state.highest_bid_team_id);
  $("#bid-leader").textContent = leader ? "Leading: " + leader.name : "Waiting for the opening bid";
  const minimum = state.current_bid ? state.current_bid + increment(state.current_bid) : player.base_price;
  $("#bid-amount").min = (minimum / currencyScale()).toFixed(3);
  $("#bid-amount").step = (increment(state.current_bid || player.base_price) / currencyScale()).toFixed(3);
  $("#bid-amount").placeholder = "Minimum " + money(minimum);
  $("#team-strip").innerHTML = state.teams.slice(0,5).map(team => '<div class="stat"><small>'+esc(team.short_name)+' · PURSE</small><b>'+money(team.purse)+'</b><small>'+team.squad.length+'/'+state.squad_limit+' players · RTM '+(team.rtm_remaining||0)+'</small></div>').join("");
  $("#purse-table").innerHTML = state.teams.map(team => '<div class="purse-row"><span>'+esc(team.name)+' <small>('+team.squad.length+'/'+state.squad_limit+')</small><small> · '+(team.owner === "AI Franchise" ? 'AI '+esc((team.ai_style || "balanced").replaceAll("_"," "))+' · ' : '')+team.overseas_count+'/'+state.overseas_limit+' overseas · RTM '+(team.rtm_remaining||0)+'</small></span><b>'+money(team.purse)+'</b><div class="purse-bar"><i style="width:'+Math.max(0,Math.min(100,team.purse/state.starting_purse*100))+'%"></i></div></div>').join("");
  $("#bid-tape").innerHTML = state.bid_history.slice(-12).reverse().map(bid => '<div class="bid-entry"><span>'+esc(bid.team_name)+'<small>'+esc(bid.participant)+'</small></span><b>'+money(bid.amount)+'</b></div>').join("") || '<p class="hint">No bids yet. Open the bidding.</p>';
  $("#last-result").textContent = state.last_result || "";
  const mine = myTeam();
  $("#simulate-remaining").classList.toggle("hidden", !isHost());
  $("#simulate-remaining").disabled = !isHost() || state.is_paused;
  $("#place-bid").disabled = !mine || state.is_paused || state.rtm_window_open || state.highest_bid_team_id === mine?.id || mine?.squad.length >= state.squad_limit;
  const canRtm = !!(state.rtm_window_open && mine && player.rtm_team_id === mine.id && (mine.rtm_remaining||0) > 0);
  $("#exercise-rtm").classList.toggle("hidden",!canRtm);
  $("#exercise-rtm").disabled = !canRtm || mine.purse < state.current_bid;
  $("#exercise-rtm").textContent = "Match " + money(state.current_bid) + " · RTM (" + (mine?.rtm_remaining||0) + " left)";
  $("#bid-amount").disabled = $("#place-bid").disabled;
  $("#pause-auction").classList.toggle("hidden", !isHost() || state.is_paused);
  $("#resume-auction").classList.toggle("hidden", !isHost() || !state.is_paused);
  $("#advance").disabled = !isHost() || state.is_paused || (state.bid_deadline && new Date(state.bid_deadline).getTime() > Date.now());
  $("#skip-player").disabled = !isHost() || state.is_paused || !!state.highest_bid_team_id;
  $("#pass-vote").disabled = !state.participants?.includes(manager) || state.is_paused || !!state.highest_bid_team_id;
  $("#pass-vote").textContent = "Vote to pass ("+(state.pass_votes?.[player.id]?.length || 0)+"/"+(state.participants?.length || 0)+")";
  $("#advance").classList.toggle("hidden", !isHost());
  $("#skip-player").classList.toggle("hidden", !isHost());
  $("#chat-form").classList.toggle("hidden", !state.participants?.some(p => p.toLowerCase() === manager.toLowerCase()));
}
async function syncServerClock() { try { const before = Date.now(); const result = await api("/api/auction/time"); const after = Date.now(); serverOffsetMs = new Date(result.server_time).getTime() - ((before + after) / 2); } catch {} }
function updateTimer() {
  if (!state || state.status !== "live") return;
  const remaining = state.is_paused ? Math.max(0, Math.ceil((new Date(state.bid_deadline || Date.now()) - (Date.now() + serverOffsetMs)) / 1000)) : Math.max(0, Math.ceil((new Date(state.bid_deadline || Date.now()) - Date.now()) / 1000));
  $("#timer").textContent = state.is_paused ? "Ⅱ" : remaining;
  $("#timer").classList.toggle("urgent", !state.is_paused && remaining <= 5);
  $("#timer").style.borderColor = state.is_paused ? "#c79b48" : remaining <= 5 ? "#d76e59" : "#c79b48";
  $("#advance").disabled = !isHost() || state.is_paused || remaining > 0;
}
function renderChat() {
  const box = $("#chat-messages"); if (!box || !state) return;
  box.innerHTML = (state.messages || []).slice(-60).map(message => '<div class="chat-line"><b>'+esc(message.participant)+'</b><span>'+esc(message.text)+'</span><small>'+new Date(message.at).toLocaleTimeString([], {hour:"2-digit",minute:"2-digit"})+'</small></div>').join("") || '<p class="hint">Room chat will appear here.</p>';
  box.scrollTop = box.scrollHeight;
}
function renderActivity() {
  const box = $("#activity-feed"); if (!box || !state) return;
  box.innerHTML = (state.activity || []).slice(-40).reverse().map(event => '<div class="activity-line"><b>'+esc(event.actor)+'</b><span>'+esc(event.summary)+'</span><small>'+new Date(event.at).toLocaleTimeString([], {hour:"2-digit",minute:"2-digit"})+'</small></div>').join("") || '<p class="hint">Auction events will appear here.</p>';
}
async function renderComplete() {
  try {
    const [legacy, scout] = await Promise.all([
      api("/api/auction/rooms/"+roomCode+"/analysis"),
      api("/api/auction/rooms/"+roomCode+"/scout-report")
    ]);
    $("#final-analysis").innerHTML = legacy.map(team => '<div class="analysis-card"><b>'+esc(team.team)+'</b><strong>'+team.squad_rating+'/100</strong><p>'+team.players+' players · '+team.overseas+' overseas · '+money(team.purse_remaining)+' left</p><p>'+esc(Object.entries(team.role_counts||{}).map(([role,count])=>role+": "+count).join(" · "))+'</p><p>'+esc(team.verdict)+'</p></div>').join("");
    $("#scout-report").innerHTML = scout.reports.map(team => '<div class="analysis-card scout-card"><div class="grade">'+esc(team.grade)+'</div><b>'+esc(team.team)+'</b><strong>'+team.rating+'/100</strong><p>'+team.squad_size+'/'+team.required_players+' players · '+team.overseas+' overseas</p><p>'+esc(Object.entries(team.role_counts||{}).map(([role,count])=>role+": "+count).join(" · "))+'</p><p>'+esc(team.verdict)+'</p></div>').join("");
    $("#run-ai-scout").classList.toggle("hidden", !isHost());
    renderTradeDesk();
    loadAuctionStats();
  } catch (error) { $("#scout-report").textContent = "Scout report unavailable: " + error.message; }
}
function renderTradeDesk() {
  const own = myTeam();
  const previousTarget = $("#trade-target").value;
  const targets = state.teams.filter(team => team.id !== own?.id && team.owner !== "AI Franchise");
  $("#trade-target").innerHTML = targets.map(team => '<option value="'+team.id+'">'+esc(team.name)+' · '+esc(team.owner)+'</option>').join("") || '<option value="">No human-managed teams available</option>';
  const target = targets.find(team => team.id === previousTarget) || targets[0];
  if (target) $("#trade-target").value = target.id;
  const fillPlayers = (select, team) => {
    select.innerHTML = (team?.squad || []).map(id => {
      const player = state.players.find(p => p.id === id);
      return player ? '<option value="'+player.id+'">'+esc(player.name)+' · '+esc(player.role)+'</option>' : "";
    }).join("");
  };
  fillPlayers($("#trade-offer"), own);
  fillPlayers($("#trade-request"), target);
  $("#propose-trade").disabled = !own || !target;
  $("#trade-inbox").innerHTML = (state.trades || []).map(trade => {
    const offering = state.teams.find(team => team.id === trade.from_team_id);
    const receiving = state.teams.find(team => team.id === trade.to_team_id);
    const incoming = receiving?.owner?.toLowerCase() === manager.toLowerCase() && trade.status === "pending";
    const offered = trade.offered_player_ids.map(id => state.players.find(p=>p.id===id)?.name || id).join(", ");
    const requested = trade.requested_player_ids.map(id => state.players.find(p=>p.id===id)?.name || id).join(", ");
    return '<div class="trade-item"><b>'+esc(offering?.name)+' ↔ '+esc(receiving?.name)+'</b><p>Offer: '+esc(offered || "—")+' · Request: '+esc(requested || "—")+'</p><small>'+esc(trade.status.toUpperCase())+'</small>'+(incoming?'<button data-trade="'+trade.id+'" data-accept="true">Accept</button><button data-trade="'+trade.id+'" data-accept="false">Decline</button>':'')+'</div>';
  }).join("") || '<p class="hint">No trade proposals yet.</p>';
  $("#trade-inbox").querySelectorAll("[data-trade]").forEach(button => button.addEventListener("click", async () => {
    try {
      const result = await api("/api/auction/rooms/"+roomCode+"/trades/"+button.dataset.trade+"/respond","POST",{participant:manager,accept:button.dataset.accept==="true"});
      renderRoom(result);
    } catch (error) { alert(error.message); }
  }));
}
async function loadAuctionStats() { try { const stats = await api("/api/auction/stats"); $("#auction-stats").innerHTML = '<div><b>'+stats.total_auctions+'</b><small>AUCTIONS</small></div><div><b>'+stats.completed_auctions+'</b><small>COMPLETED</small></div><div><b>'+stats.total_players_sold+'</b><small>PLAYERS SOLD</small></div><div><b>'+stats.total_bids+'</b><small>BIDS PLACED</small></div>'; } catch { $("#auction-stats").textContent = ""; } }
async function loadRooms() {
  try {
    const rooms = await api("/api/auction/rooms");
    $("#rooms-list").innerHTML = rooms.length ? rooms.map(room => '<div class="room-item"><span><b>'+esc(room.name)+'</b><br><small>'+room.code+' · '+room.mode+' · '+room.status+'</small></span><button data-room="'+room.code+'">View room</button></div>').join("") : "No active public rooms yet.";
    $("#rooms-list").querySelectorAll("[data-room]").forEach(button => button.addEventListener("click", async () => {
      try {
        const room = await api("/api/auction/rooms/"+button.dataset.room);
        if (room.status === "lobby") {
          $("#join-room [name=code]").value = room.code;
          $("#join-room [name=code]").dispatchEvent(new Event("change"));
          $("#join-message").textContent = "Room selected. Enter your manager name and join a franchise.";
          $("#join-room").scrollIntoView({behavior:"smooth",block:"center"});
        } else showRoom(room);
      } catch (error) { alert(error.message); }
    }));
  } catch { $("#rooms-list").textContent = "Room list unavailable."; }
}
async function loadPlayers(append = false) {
  if (playerLoading) return;
  playerLoading = true;
  const moreButton = $("#load-more-players");
  if (moreButton) moreButton.disabled = true;
  try {
    const params = new URLSearchParams();
    if ($("#player-search").value) params.set("search",$("#player-search").value);
    if ($("#role-filter").value) params.set("role",$("#role-filter").value);
    if ($("#country-filter").value) params.set("country",$("#country-filter").value);
    const requestedPage = append ? playerPage + 1 : 1;
    params.set("page",String(requestedPage));
    params.set("pageSize","60");
    const result = await api("/api/auction/players?"+params.toString());
    const countrySelect = $("#country-filter");
    const selectedCountry = countrySelect.value;
    const knownCountries = result.countries || [];
    countrySelect.innerHTML = '<option value="">All countries</option>' + knownCountries.map(country => '<option value="'+esc(country)+'">'+esc(country)+'</option>').join("");
    if (knownCountries.includes(selectedCountry)) countrySelect.value = selectedCountry;
    const source = $("#pool-source");
    if (source) source.textContent = result.source + " · Showing " + Math.min(requestedPage * result.page_size, result.total) + " of " + result.total + " matching players";
    const cards = result.players.map(player => '<article class="pool-card">'+playerPortrait(player,"pool-avatar")+'<span class="rating">'+player.rating+'</span><b>'+esc(player.name)+'</b><small>'+esc(player.role)+' · '+esc(player.country)+'</small><div class="price">'+money(player.base_price)+' <small>game base</small></div></article>').join("");
    if (append) $("#pool-grid").insertAdjacentHTML("beforeend",cards);
    else $("#pool-grid").innerHTML = cards || '<p class="hint">No players match these filters.</p>';
    playerPage = requestedPage;
    playerHasMore = !!result.has_more;
    if (moreButton) moreButton.classList.toggle("hidden",!playerHasMore);
  } catch (error) {
    if (!append) $("#pool-grid").textContent = "Real player catalogue unavailable: " + error.message;
    else setMessage("Could not load the next player page: " + error.message);
  } finally {
    playerLoading = false;
    if (moreButton) moreButton.disabled = !playerHasMore;
  }
}

async function loadIplProfiles() {
  try {
    iplProfiles = await api("/api/auction/ipl/seasons");
    applyIplSeason();
  } catch (error) {
    $("#ipl-season-summary").textContent = "IPL season rules could not be loaded: " + error.message;
  }
}
function formatProfileMoney(profile, units) {
  if (units == null) return "Not recorded";
  return profile.currency === "USD"
    ? "$" + (Number(units) / 1000).toFixed(2) + "m"
    : "₹" + (Number(units) / 100).toFixed(2) + " Cr";
}
function applyIplSeason() {
  const selected = $("#ipl-season");
  if (!selected) return;
  const profile = iplProfiles.find(item => String(item.season) === selected.value);
  const custom = !profile;
  const controls = ["[name=team_count]","[name=purse]","[name=squad_limit]","[name=overseas_limit]"];
  controls.forEach(selector => { const input = $("#create-room "+selector); if (input) input.disabled = !custom; });
  const purseLabel = $("#purse-label");
  if (purseLabel) purseLabel.childNodes[0].textContent = profile?.currency === "USD" ? "Team purse (USD million)" : "Team purse (₹ crore)";
  if (custom) {
    const purse = $("#create-room [name=purse]");
    if (purse) purse.value = "120";
    $("#ipl-season-summary").textContent = "Custom mode: use StumpScore's own purse, squad and overseas settings.";
    loadFranchiseOptions();
    return;
  }
  const teamSelect = $("#create-room [name=team_count]");
  if (![...teamSelect.options].some(option => Number(option.value) === profile.team_count)) {
    const option = document.createElement("option"); option.value = String(profile.team_count); option.textContent = String(profile.team_count); teamSelect.add(option);
  }
  teamSelect.value = String(profile.team_count);
  $("#create-room [name=purse]").value = profile.currency === "USD" ? (profile.purse_units / 1000).toFixed(2) : (profile.purse_units / 100).toFixed(2);
  $("#create-room [name=squad_limit]").value = String(profile.max_squad);
  $("#create-room [name=squad_limit]").max = "33";
  $("#create-room [name=overseas_limit]").value = String(profile.overseas_squad_limit);
  $("#create-room [name=overseas_limit]").max = "11";
  $("#create-room [name=format]").value = "mega";
  loadFranchiseOptions();
  $("#ipl-season-summary").textContent = profile.season + " · " + profile.auction_type.toUpperCase() + " · " + formatProfileMoney(profile,profile.purse_units) + " purse cap per franchise · " + profile.team_count + " teams · " + profile.min_squad + "–" + profile.max_squad + " squad players · max " + profile.overseas_squad_limit + " overseas in squad / " + profile.overseas_playing_xi_limit + " in XI · " + profile.retention_limit + " combined retention/RTM limit · up to " + profile.rtm_limit + " RTM cards where applicable. " + (profile.retained_players_count == null ? "" : "Recorded retained/carried: " + profile.retained_players_count + ". ") + (profile.available_auction_slots == null ? "" : "Open slots: " + profile.available_auction_slots + ". ") + profile.rules_note + " SEASON POOL STATUS: " + (profile.auction_pool_ready ? "VERIFIED AND READY" : "NOT READY — complete official entrant and retained-squad snapshots are still required; no other season's players will be shown.");
}
async function loadFranchiseOptions() {
  const season = $("#ipl-season")?.value || "";
  const count = Number($("#create-room [name=team_count]")?.value || 10);
  const select = $("#franchise-choice");
  if (!select) return;
  const query = new URLSearchParams({count:String(count)});
  if (season) query.set("season",season);
  const previous = select.value;
  try {
    const result = await api("/api/auction/franchises?"+query.toString());
    select.innerHTML = result.franchises.map(name => '<option value="'+esc(name)+'">'+esc(name)+'</option>').join("");
    if (result.franchises.includes(previous)) select.value = previous;
  } catch (error) {
    select.innerHTML = '<option value="">Franchise list unavailable</option>';
    $("#create-message").textContent = "Could not load franchises: " + error.message;
  }
}
async function loadIplHistory() {
  const season = $("#archive-season").value;
  const summary = $("#ipl-history-summary"), table = $("#ipl-history-table");
  summary.textContent = "Loading " + season + " auction archive…";
  table.innerHTML = "";
  try {
    const result = await api("/api/auction/ipl/history/" + season);
    const p = result.profile;
    const price = formatProfileMoney(p,p.record_price_units);
    summary.innerHTML = '<div class="history-stat"><small>AUCTION TYPE</small><b>'+esc(p.auction_type.toUpperCase())+'</b></div><div class="history-stat"><small>FRANCHISE PURSE</small><b>'+esc(price)+'</b></div><div class="history-stat"><small>FRANCHISES</small><b>'+p.team_count+'</b></div><div class="history-stat"><small>SQUAD / OVERSEAS</small><b>'+p.min_squad+'–'+p.max_squad+' / '+p.overseas_squad_limit+'</b></div><div class="history-stat"><small>RECORD BUY</small><b>'+esc(p.record_buy || "Not recorded")+'</b><small>'+esc(p.record_team || "")+' · '+esc(price)+'</small></div><div class="history-stat"><small>PLAYERS SOLD</small><b>'+(p.players_sold ?? "Not recorded")+'</b></div>';
    const totalSpent = p.total_spent_units == null ? "Not recorded" : formatProfileMoney(p,p.total_spent_units);
    const seededContracts = (result.contracts || []).filter(item => ["retained","carried","draft","traded"].includes(item.how)).length;
    const retentionFacts = p.retained_players_count == null ? "" : " · Official retained/carried count: " + p.retained_players_count + (p.retained_overseas_players == null ? "" : " (" + p.retained_overseas_players + " overseas)") + (result.available ? " · Preloadable retained/carried/draft/trade rows in dataset: " + seededContracts : "") + (p.available_auction_slots == null ? "" : " · Slots entering auction: " + p.available_auction_slots) + (p.available_overseas_slots == null ? "" : " (" + p.available_overseas_slots + " overseas)") + (p.retention_spend_units == null ? "" : " · Retention spend: " + formatProfileMoney(p,p.retention_spend_units)) + (p.combined_remaining_purse_units == null ? "" : " · Combined remaining purse: " + formatProfileMoney(p,p.combined_remaining_purse_units));
    const shortlistFacts = p.official_shortlist_count == null ? "" : " · Official shortlist: " + p.official_shortlist_count + " players (" + p.official_shortlist_indian_count + " Indian, " + p.official_shortlist_overseas_count + " overseas, " + p.official_shortlist_associate_count + " Associate). Reserve-price bands: " + Object.entries(p.reserve_price_bands || {}).map(([price,count]) => formatProfileMoney(p,Number(price)) + " × " + count).join(", ") + (p.official_auction_list_url ? ' · <a href="' + esc(p.official_auction_list_url) + '" target="_blank" rel="noopener">Official auction shortlist PDF</a>' : "");
    summary.insertAdjacentHTML("beforeend",'<div class="history-note">'+esc(p.season+" · "+(p.auction_date || "Date not recorded")+" · "+(p.venue || "Venue not recorded"))+' · Total auction spend: '+esc(totalSpent)+esc(retentionFacts)+shortlistFacts+'. '+esc(p.rules_note)+'</div>');
    const teamSpending = p.team_spending || [];
    if (teamSpending.length && Number(season) >= 2018) {
      const teamRows = teamSpending.map(team => '<tr><td><b>'+esc(team.team)+'</b></td><td>'+team.players_bought+'</td><td>'+esc(formatProfileMoney(p,Number(team.spent_units)))+'</td><td>'+esc(team.top_buy)+'</td><td>'+esc(formatProfileMoney(p,Number(team.top_buy_price_units)))+'</td></tr>').join("");
      table.innerHTML = '<h3>Franchise spending and leading buys</h3><div class="history-table-scroll"><table><thead><tr><th>Franchise</th><th>Players bought</th><th>Total spend</th><th>Highest-priced buy</th><th>Price</th></tr></thead><tbody>'+teamRows+'</tbody></table></div>';
    }
    if (Number(season) < 2018) {
      const archiveLink = p.historical_archive_url ? ' <a href="'+esc(p.historical_archive_url)+'" target="_blank" rel="noopener">Open source archive ↗</a>' : "";
      table.insertAdjacentHTML("beforeend", '<p class="hint">Loading the published player-by-player sale ledger…</p>');
      try {
        const archive = await api("/api/auction/ipl/history/" + season + "/sales");
        if (!archive.available || !archive.sales?.length) {
          table.insertAdjacentHTML("beforeend", '<p class="hint">'+esc(archive.note || "The source sale ledger is temporarily unavailable.")+archiveLink+'</p>');
          return;
        }
        const spendByFranchise = new Map();
        for (const sale of archive.sales) {
          const key = sale.franchise;
          if (!spendByFranchise.has(key)) spendByFranchise.set(key, {count:0, spent:0, topBuy:"—", topPrice:-1});
          const entry = spendByFranchise.get(key);
          const amount = Number(sale.sold_units || 0);
          entry.count++;
          entry.spent += amount;
          if (amount > entry.topPrice) { entry.topPrice = amount; entry.topBuy = sale.player; }
        }
        const derivedSpendRows = [...spendByFranchise.entries()].sort((a,b)=>b[1].spent-a[1].spent)
          .map(([team,entry])=>'<tr><td><b>'+esc(team)+'</b></td><td>'+entry.count+'</td><td>'+esc(formatProfileMoney(p,entry.spent))+'</td><td>'+esc(entry.topBuy)+'</td><td>'+esc(entry.topPrice < 0 ? "—" : formatProfileMoney(p,entry.topPrice))+'</td></tr>').join("");
        if (derivedSpendRows) table.insertAdjacentHTML("beforeend", '<h3>Franchise spending calculated from published sale rows</h3><div class="history-table-scroll"><table><thead><tr><th>Franchise</th><th>Players bought</th><th>Total spend</th><th>Highest-priced buy</th><th>Price</th></tr></thead><tbody>'+derivedSpendRows+'</tbody></table></div>');
        const salesRows = archive.sales.map(item => '<tr><td><b>'+esc(item.player)+'</b></td><td>'+esc(item.franchise)+'</td><td>'+esc(item.base_price || "Not published")+'</td><td><b>'+esc(item.sold_price)+'</b></td></tr>').join("");
        const countNote = p.players_sold != null && Number(p.players_sold) !== archive.sales.length
          ? ' Source-count discrepancy: the season profile records '+p.players_sold+' sold players while this archive lists '+archive.sales.length+'. Both values are shown without silently changing either source.'
          : '';
        table.insertAdjacentHTML("beforeend", '<h3>Published player-by-player auction sales</h3><div class="history-table-scroll"><table><thead><tr><th>Player</th><th>Winning franchise</th><th>Base price</th><th>Winning price</th></tr></thead><tbody>'+salesRows+'</tbody></table></div><p class="hint">Loaded '+archive.sales.length+' published sales from Fine Leg XI.'+esc(countNote)+' This is the sale ledger, not a timestamped bid-by-bid transcript. Unsold shortlist entries and retention/trade contracts are separate records and are not inferred from missing sales. '+archiveLink+'</p>');
      } catch (archiveError) {
        table.insertAdjacentHTML("beforeend", '<p class="hint">Player-level archive could not be loaded: '+esc(archiveError.message)+archiveLink+'</p>');
      }
      return;
    }
    if (!result.available) {
      const archiveLink = p.historical_archive_url ? ' <a href="'+esc(p.historical_archive_url)+'" target="_blank" rel="noopener">Open the full sale-by-sale archive ↗</a>' : "";
      table.insertAdjacentHTML("beforeend", '<p class="hint">'+esc(result.note)+' Historical record-buy information is shown above.'+archiveLink+'</p>');
      return;
    }
    const rows = result.sold_players || [];
    table.innerHTML = '<h3>Actual sold-player bidding records</h3><div class="history-table-scroll"><table><thead><tr><th>Player</th><th>Auction set</th><th>Winning franchise</th><th>Sold price</th><th>Teams bidding</th><th>Highest losing bid</th><th>RTM</th></tr></thead><tbody>'+rows.map(item=>{
      const runner = item.bidding_history?.find(x=>x.underbidder==="true");
      return '<tr><td><b>'+esc(item.name)+'</b><small>'+esc(item.player?.country || "")+' · '+esc(item.player?.role || "")+'</small></td><td>'+esc(item.auction_set || "—")+'</td><td>'+esc(item.winner || "—")+'</td><td>'+esc(formatProfileMoney({currency:"INR"},Number(item.sold_price_lakh)))+'</td><td>'+esc(item.bidders || "—")+'</td><td>'+esc(runner ? formatProfileMoney({currency:"INR"},Number(runner.last_bid_lakh)) : "—")+'</td><td>'+ (item.rtm==="true" ? "Yes" : "No")+'</td></tr>';
    }).join("")+'</tbody></table></div><p class="hint">Showing all '+rows.length+' recorded sold-player bidding histories.</p>';
    const purseRows = Object.entries(p.team_purse_units || {});
    if (purseRows.length) {
      const rtmMap = p.team_rtm_remaining || {};
      const purseTable = purseRows.map(([team,units]) => '<tr><td><b>'+esc(team)+'</b></td><td>'+esc(formatProfileMoney(p,Number(units)))+'</td><td>'+esc(rtmMap[team] == null ? "—" : rtmMap[team])+'</td></tr>').join("");
      table.insertAdjacentHTML("afterbegin",'<h3>Franchise opening purse and RTM cards</h3><div class="history-table-scroll"><table><thead><tr><th>Franchise</th><th>Purse entering auction</th><th>RTM cards remaining</th></tr></thead><tbody>'+purseTable+'</tbody></table></div>');
    }
    const contracts = (result.contracts || []).slice().sort((a,b)=>Number(b.price_lakh||0)-Number(a.price_lakh||0));
    const contractHtml = contracts.map(item => '<tr><td><b>'+esc(item.name)+'</b></td><td>'+esc(item.team_name||"—")+'</td><td>'+esc(item.how||"—")+'</td><td>'+esc(item.price_lakh==null?"—":formatProfileMoney({currency:"INR"},Number(item.price_lakh)))+'</td><td>'+esc(item.matches??"—")+'</td><td>'+esc(item.runs??"—")+'</td><td>'+esc(item.wickets??"—")+'</td><td>'+esc(item.strike_rate??"—")+'</td><td>'+esc(item.economy??"—")+'</td></tr>').join("");
    table.insertAdjacentHTML("beforeend", `<h3>Squad contracts and season performance</h3><div class="history-table-scroll"><table><thead><tr><th>Player</th><th>Franchise</th><th>Acquisition</th><th>Contract</th><th>Matches</th><th>Runs</th><th>Wickets</th><th>Strike rate</th><th>Economy</th></tr></thead><tbody>${contractHtml}</tbody></table></div><p class="hint">Showing all ${contracts.length} available contract and season-performance records. Performance fields are unavailable for IPL 2027 in this source.</p>`);
  } catch (error) { summary.textContent = "Auction archive unavailable: " + error.message; }
}

$("#player-search").addEventListener("input",() => loadPlayers(false));
$("#role-filter").addEventListener("change",() => loadPlayers(false));
$("#country-filter").addEventListener("change",() => loadPlayers(false));
$("#load-more-players").addEventListener("click",() => loadPlayers(true));
async function loadRoomFromQuery() {
  const code = new URLSearchParams(location.search).get("room");
  if (!code) return;
  $("#join-room [name=code]").value = code.toUpperCase();
  try {
    const saved = sessionStorage.getItem("stumpscore:auction:"+code.toUpperCase());
    if (saved) {
      const session = JSON.parse(saved);
      participantToken = session.token || "";
      manager = session.manager || "";
    }
    const room = await api("/api/auction/rooms/"+code.toUpperCase());
    $("#join-team").innerHTML = room.teams.filter(team => team.owner === "AI Franchise").map(team => '<option value="'+team.id+'">'+esc(team.name)+'</option>').join("") || '<option value="">No franchises available</option>';
    if (room.status === "lobby") {
      $("#join-message").textContent = "Invite link recognised. Enter your manager name and choose a franchise.";
      $("#join-room").scrollIntoView({behavior:"smooth",block:"center"});
    } else {
      $("#join-message").textContent = "This auction has already started. Showing a live room preview.";
      showRoom(room);
    }
  } catch (error) { $("#join-message").textContent = error.message; }
}

function downloadJson(filename, value) {
  const blob = new Blob([JSON.stringify(value, null, 2)], {type:"application/json"});
  const url = URL.createObjectURL(blob);
  const link = document.createElement("a");
  link.href = url; link.download = filename; link.click();
  URL.revokeObjectURL(url);
}
async function loadJoinTeams() {
  const code = $("#join-room [name=code]").value.trim().toUpperCase();
  if (!/^[0-9A-F]{12}$/.test(code)) return;
  try {
    const room = await api("/api/auction/rooms/"+code);
    $("#join-team").innerHTML = room.teams.filter(team => team.owner === "AI Franchise")
      .map(team => '<option value="'+esc(team.id)+'">'+esc(team.name)+'</option>').join("")
      || '<option value="">No franchises available</option>';
    $("#join-message").textContent = room.status === "lobby"
      ? "Room found. Choose an available franchise and join."
      : "This room has already started and is no longer accepting managers.";
  } catch (error) { $("#join-message").textContent = error.message; }
}
$("#join-room [name=code]").addEventListener("change", loadJoinTeams);
$("#join-room [name=code]").addEventListener("blur", loadJoinTeams);
$("#create-room").addEventListener("submit", async event => {
  event.preventDefault();
  const form = new FormData(event.currentTarget);
  const host = String(form.get("host") || "").trim();
  const payload = {
    name:String(form.get("name") || "").trim(), host,
    mode:String(form.get("mode") || "multiplayer"),
    team_count:Number(form.get("team_count") || 10),
    format:String(form.get("format") || "mega"),
    purse:Math.round(Number(form.get("purse") || 120) * 100),
    squad_limit:Number(form.get("squad_limit") || 25),
    overseas_limit:Number(form.get("overseas_limit") || 8),
    bid_timer_seconds:Number(form.get("bid_timer_seconds") || 20),
    ipl_season:form.get("ipl_season") ? Number(form.get("ipl_season")) : null,
    franchise:String(form.get("franchise") || ""),
    is_public:String(form.get("is_public")) === "true"
  };
  const message=$("#create-message");
  try {
    message.textContent="Creating your auction room…";
    const created=await api("/api/auction/rooms","POST",payload);
    manager=host;
    participantToken=created.participant_token;
    sessionStorage.setItem("stumpscore:auction:"+created.state.code,JSON.stringify({token:participantToken,manager}));
    message.textContent="Room created. Your private manager session is ready for this browser tab.";
    showRoom(created.state);
  } catch(error) { message.textContent=error.message; }
});
$("#join-room").addEventListener("submit", async event => {
  event.preventDefault();
  const form=new FormData(event.currentTarget);
  const code=String(form.get("code") || "").trim().toUpperCase();
  const participant=String(form.get("participant") || "").trim();
  const teamId=String(form.get("team_id") || "");
  try {
    $("#join-message").textContent="Joining auction room…";
    const joined=await api("/api/auction/rooms/"+code+"/join","POST",{participant,team_id:teamId});
    manager=participant;
    participantToken=joined.participant_token;
    sessionStorage.setItem("stumpscore:auction:"+joined.state.code,JSON.stringify({token:participantToken,manager}));
    $("#join-message").textContent="Joined successfully. Your private manager session is active in this tab.";
    showRoom(joined.state);
  } catch(error) { $("#join-message").textContent=error.message; }
});
$("#start-auction").addEventListener("click", async () => {
  if(!roomCode || !manager) return;
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/start?host="+encodeURIComponent(manager),"POST")); }
  catch(error) { setMessage(error.message); }
});
$("#exercise-rtm").addEventListener("click", async () => {
  try {
    renderRoom(await api("/api/auction/rooms/"+roomCode+"/rtm","POST",{participant:manager}));
    setMessage("Right to Match exercised. Player awarded to your franchise.");
  } catch(error) { setMessage(error.message); }
});
$("#place-bid").addEventListener("click", async () => {
  const amount=Number($("#bid-amount").value) * currencyScale();
  if(!roomCode || !manager || !Number.isFinite(amount) || amount<=0) return setMessage("Enter a valid bid amount.");
  try {
    renderRoom(await api("/api/auction/rooms/"+roomCode+"/bid","POST",{participant:manager,amount}));
    $("#bid-amount").value="";
    setMessage("Bid placed.");
  } catch(error) { setMessage(error.message); }
});
$("#simulate-remaining").addEventListener("click", async () => {
  if (!roomCode || !manager || !confirm("Fast-forward every remaining lot? All franchises, including yours, will be managed by the simulator for the remaining players.")) return;
  const button = $("#simulate-remaining");
  button.disabled = true; button.textContent = "Simulating…";
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/simulate?host="+encodeURIComponent(manager),"POST")); setMessage("Remaining auction simulated. Review the final sold, unsold and squad reports."); }
  catch(error) { setMessage(error.message); }
  finally { button.disabled = false; button.textContent = "Simulate remaining auction ↠"; }
});
$("#advance").addEventListener("click", async () => {
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/advance?host="+encodeURIComponent(manager),"POST")); }
  catch(error) { setMessage(error.message); }
});
$("#skip-player").addEventListener("click", async () => {
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/skip?host="+encodeURIComponent(manager),"POST")); }
  catch(error) { setMessage(error.message); }
});
$("#pass-vote").addEventListener("click", async () => {
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/pass","POST",{participant:manager,text:"pass"})); }
  catch(error) { setMessage(error.message); }
});
$("#pause-auction").addEventListener("click", async () => {
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/pause?host="+encodeURIComponent(manager),"POST")); }
  catch(error) { setMessage(error.message); }
});
$("#resume-auction").addEventListener("click", async () => {
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/resume?host="+encodeURIComponent(manager),"POST")); }
  catch(error) { setMessage(error.message); }
});
$("#chat-form").addEventListener("submit", async event => {
  event.preventDefault();
  const input=$("#chat-input"), text=input.value.trim();
  if(!text) return;
  try { renderRoom(await api("/api/auction/rooms/"+roomCode+"/chat","POST",{participant:manager,text})); input.value=""; }
  catch(error) { setMessage(error.message); }
});
$("#propose-trade").addEventListener("click", async () => {
  const offer=[...$("#trade-offer").selectedOptions].map(option=>option.value);
  const request=[...$("#trade-request").selectedOptions].map(option=>option.value);
  try {
    renderRoom(await api("/api/auction/rooms/"+roomCode+"/trades","POST",{
      participant:manager,target_team_id:$("#trade-target").value,offer_player_ids:offer,request_player_ids:request
    }));
  } catch(error) { alert(error.message); }
});
$("#run-ai-scout").addEventListener("click", async () => {
  try {
    const report=await api("/api/auction/rooms/"+roomCode+"/scout-report/ai?host="+encodeURIComponent(manager),"POST");
    $("#ai-scout-output").textContent=JSON.stringify(report,null,2);
  } catch(error) { $("#ai-scout-output").textContent=error.message; }
});
$("#export-results").addEventListener("click", async () => {
  try { downloadJson("stumpscore-auction-"+roomCode+".json",await api("/api/auction/rooms/"+roomCode+"/export")); }
  catch(error) { alert(error.message); }
});
$("#poster-export").addEventListener("click", () => {
  if(!state) return;
  const canvas=document.createElement("canvas"); canvas.width=1200; canvas.height=1500;
  const ctx=canvas.getContext("2d");
  ctx.fillStyle="#102b21"; ctx.fillRect(0,0,canvas.width,canvas.height);
  ctx.fillStyle="#e8c77b"; ctx.font="bold 54px sans-serif"; ctx.fillText("STUMPSCORE",80,110);
  ctx.fillStyle="#ffffff"; ctx.font="bold 48px sans-serif"; ctx.fillText("AUCTION RESULTS",80,190);
  ctx.font="28px sans-serif"; ctx.fillStyle="#c8d5cd"; ctx.fillText(state.name,80,245);
  let y=330;
  state.teams.slice(0,10).forEach((team,index)=>{
    ctx.fillStyle="#1d4435"; ctx.fillRect(70,y-42,1060,105);
    ctx.fillStyle="#e8c77b"; ctx.font="bold 30px sans-serif"; ctx.fillText((index+1)+". "+team.name,100,y);
    ctx.fillStyle="#ffffff"; ctx.font="24px sans-serif";
    ctx.fillText(team.squad.length+" players  ·  "+team.overseas_count+" overseas  ·  "+money(team.purse)+" remaining",100,y+42);
    y+=115;
  });
  ctx.fillStyle="#a9b9af"; ctx.font="20px sans-serif"; ctx.fillText("Simulation results · "+new Date().toLocaleDateString(),80,1450);
  const link=document.createElement("a"); link.download="stumpscore-squad-poster-"+roomCode+".png";
  link.href=canvas.toDataURL("image/png"); link.click();
});
$("#copy-code").addEventListener("click", async () => {
  const url=location.origin+"/auction.html?room="+encodeURIComponent(roomCode);
  try { await navigator.clipboard.writeText(url); $("#copy-code").textContent="Invite link copied"; }
  catch { $("#copy-code").textContent=roomCode; }
});
$("#new-auction").addEventListener("click", () => {
  if(hub) hub.stop().catch(()=>{});
  state=null; roomCode=null; manager=""; participantToken=""; connectedRoom=null; hub=null;
  $("#arena").classList.add("hidden"); $("#setup").classList.remove("hidden");
  $("#create-message").textContent="Room codes are generated automatically.";
});

if (!timerLoop) timerLoop = setInterval(updateTimer,250);
syncServerClock(); setInterval(syncServerClock,30000); loadAuctionStats(); loadRooms(); loadPlayers(); loadRoomFromQuery();

$("#ipl-season").addEventListener("change",applyIplSeason);
$("#create-room [name=team_count]").addEventListener("change",loadFranchiseOptions);
loadIplProfiles();
