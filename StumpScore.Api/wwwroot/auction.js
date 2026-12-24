const $ = selector => document.querySelector(selector);
let state = null, roomCode = null, manager = "", hub = null, connectedRoom = null, timerLoop = null, serverOffsetMs = 0;
const esc = value => String(value ?? "").replace(/[&<>"']/g, ch => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[ch]));
const money = value => "₹" + Number(value || 0).toLocaleString("en-IN") + "L";
async function api(path, method = "GET", body) {
  const response = await fetch(path, { method, headers: body ? {"Content-Type":"application/json"} : {}, body: body ? JSON.stringify(body) : undefined });
  const data = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error(data.detail || data.title || "Request failed");
  return data;
}
function increment(value) { return value < 100 ? 5 : value < 500 ? 10 : value < 1000 ? 20 : 25; }
function isHost() { return !!state && state.participants?.[0]?.toLowerCase() === manager.toLowerCase(); }
function myTeam() { return state?.teams?.find(team => team.owner?.toLowerCase() === manager.toLowerCase()) || null; }
function setMessage(text) { const el = $("#auction-message"); if (el) el.textContent = text || ""; }
function renderRoom(next) {
  state = next; roomCode = next.code;
  $("#room-name").textContent = next.name;
  $("#room-code").textContent = next.code;
  $("#room-mode").textContent = (next.mode || "").toUpperCase() + " · " + (next.format || "mega").toUpperCase();
  $("#room-status").textContent = next.is_paused ? "PAUSED" : (next.status || "").toUpperCase();
  $("#lobby-teams").innerHTML = next.teams.map(team => '<div class="team-chip"><b>'+esc(team.name)+'</b><small>'+esc(team.owner)+' · '+money(team.purse)+'</small></div>').join("");
  $("#lobby").classList.toggle("hidden", next.status !== "lobby");
  $("#start-auction").classList.toggle("hidden", !isHost());
  $("#live-auction").classList.toggle("hidden", next.status !== "live");
  $("#complete").classList.toggle("hidden", next.status !== "completed");
  if (next.status === "live") renderLive();
  if (next.status === "completed") renderComplete();
  renderChat();
  renderActivity();
  updateTimer();
}
function showRoom(next) {
  $("#setup").classList.add("hidden");
  $("#arena").classList.remove("hidden");
  renderRoom(next);
  connectHub();
}
function connectHub() {
  if (connectedRoom === roomCode && hub) return;
  if (hub) { const old = hub; hub = null; old.stop().catch(() => {}); }
  connectedRoom = roomCode;
  if (!window.signalR) { setMessage("Live connection library did not load. Refresh to reconnect."); return; }
  hub = new signalR.HubConnectionBuilder().withUrl("/hubs/auction?room=" + encodeURIComponent(roomCode)).withAutomaticReconnect().build();
  hub.on("AuctionUpdated", next => { if (next.code === roomCode) renderRoom(next); });
  hub.onreconnected(() => { syncServerClock(); api("/api/auction/rooms/" + roomCode).then(renderRoom).catch(() => {}); });
  hub.start().then(syncServerClock).catch(() => setMessage("Live updates are reconnecting. You can still refresh the room."));
}
function renderLive() {
  const player = state.players[state.current_player_index];
  if (!player) return;
  $("#player-number").textContent = "PLAYER " + String(state.current_player_index + 1).padStart(2, "0") + " / " + state.players.length;
  $("#player-card").innerHTML = '<div class="eyebrow">PLAYER PROFILE · '+esc(player.country.toUpperCase())+'</div><div class="player-avatar">'+esc(player.name.split(" ").map(part => part[0]).slice(0,2).join(""))+'</div><h2>'+esc(player.name)+'</h2><p>'+esc(player.role)+' · '+esc(player.batting_style)+' batter · '+esc(player.bowling_style)+' bowling</p><div class="player-tags"><span>BASE '+money(player.base_price)+'</span><span>RATING '+player.rating+'/100</span><span>'+esc(player.country)+'</span><span>'+(player.country === "India" ? "DOMESTIC" : "OVERSEAS")+'</span></div>';
  $("#current-bid").innerHTML = money(state.current_bid).replace("L", " <small>L</small>");
  const leader = state.teams.find(team => team.id === state.highest_bid_team_id);
  $("#bid-leader").textContent = leader ? "Leading: " + leader.name : "Waiting for the opening bid";
  const minimum = state.current_bid ? state.current_bid + increment(state.current_bid) : player.base_price;
  $("#bid-amount").min = minimum;
  $("#bid-amount").step = increment(state.current_bid || player.base_price);
  $("#bid-amount").placeholder = "Minimum " + money(minimum);
  $("#team-strip").innerHTML = state.teams.slice(0,5).map(team => '<div class="stat"><small>'+esc(team.short_name)+' · PURSE</small><b>'+money(team.purse)+'</b><small>'+team.squad.length+'/'+state.squad_limit+' players</small></div>').join("");
  $("#purse-table").innerHTML = state.teams.map(team => '<div class="purse-row"><span>'+esc(team.name)+' <small>('+team.squad.length+'/'+state.squad_limit+')</small><small> · '+team.overseas_count+'/'+state.overseas_limit+' overseas</small></span><b>'+money(team.purse)+'</b><div class="purse-bar"><i style="width:'+Math.max(0,Math.min(100,team.purse/state.starting_purse*100))+'%"></i></div></div>').join("");
  $("#bid-tape").innerHTML = state.bid_history.slice(-12).reverse().map(bid => '<div class="bid-entry"><span>'+esc(bid.team_name)+'<small>'+esc(bid.participant)+'</small></span><b>'+money(bid.amount)+'</b></div>').join("") || '<p class="hint">No bids yet. Open the bidding.</p>';
  $("#last-result").textContent = state.last_result || "";
  const mine = myTeam();
  $("#place-bid").disabled = !mine || state.is_paused || state.highest_bid_team_id === mine?.id || mine?.squad.length >= state.squad_limit;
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
async function loadPlayers() {
  try {
    const params = new URLSearchParams();
    if ($("#player-search").value) params.set("search",$("#player-search").value);
    if ($("#role-filter").value) params.set("role",$("#role-filter").value);
    if ($("#country-filter").value) params.set("country",$("#country-filter").value);
    const result = await api("/api/auction/players?"+params.toString());
    $("#pool-grid").innerHTML = result.players.map(player => '<article class="pool-card"><span class="rating">'+player.rating+'</span><b>'+esc(player.name)+'</b><small>'+esc(player.role)+' · '+esc(player.country)+'</small><div class="price">'+money(player.base_price)+' <small>base</small></div></article>').join("");
  } catch { $("#pool-grid").textContent = "Player pool unavailable."; }
}
$("#player-search").addEventListener("input",loadPlayers);
$("#role-filter").addEventListener("change",loadPlayers);
$("#country-filter").addEventListener("change",loadPlayers);
async function loadRoomFromQuery() {
  const code = new URLSearchParams(location.search).get("room");
  if (!code) return;
  $("#join-room [name=code]").value = code.toUpperCase();
  try {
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
if (!timerLoop) timerLoop = setInterval(updateTimer,250);
syncServerClock(); setInterval(syncServerClock,30000); loadAuctionStats(); loadRooms(); loadPlayers(); loadRoomFromQuery();
