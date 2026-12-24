const $ = selector => document.querySelector(selector);
let state = null, roomCode = null, manager = "", hub = null, connectedRoom = null, timerLoop = null;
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
  hub.onreconnected(() => api("/api/auction/rooms/" + roomCode).then(renderRoom).catch(() => {}));
  hub.start().catch(() => setMessage("Live updates are reconnecting. You can still refresh the room."));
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
}
function updateTimer() {
  if (!state || state.status !== "live") return;
  const remaining = state.is_paused ? Math.max(0, Math.ceil((new Date(state.bid_deadline || Date.now()) - Date.now()) / 1000)) : Math.max(0, Math.ceil((new Date(state.bid_deadline || Date.now()) - Date.now()) / 1000));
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
    renderTradeDesk();
  } catch (error) { $("#scout-report").textContent = "Scout report unavailable: " + error.message; }
}
function renderTradeDesk() {
  const own = myTeam();
  const targets = state.teams.filter(team => team.id !== own?.id && team.owner !== "AI Franchise");
  $("#trade-target").innerHTML = targets.map(team => '<option value="'+team.id+'">'+esc(team.name)+' · '+esc(team.owner)+'</option>').join("") || '<option value="">No human-managed teams available</option>';
  const fillPlayers = (select, team) => {
    select.innerHTML = (team?.squad || []).map(id => {
      const player = state.players.find(p => p.id === id);
      return player ? '<option value="'+player.id+'">'+esc(player.name)+' · '+esc(player.role)+'</option>' : "";
    }).join("");
  };
  fillPlayers($("#trade-offer"), own);
  const target = targets.find(team => team.id === $("#trade-target").value) || targets[0];
  fillPlayers($("#trade-request"), target);
  $("#trade-inbox").innerHTML = (state.trades || []).map(trade => {
    const from = state.teams.find(team => team.id === trade.from_team_id);
    const to = state.teams.find(team => team.id === trade.to_team_id);
    const incoming = to?.owner?.toLowerCase() === manager.toLowerCase() && trade.status === "pending";
    const canRespond = incoming;
    const offered = trade.offered_player_ids.map(id => state.players.find(p=>p.id===id)?.name || id).join(", ");
    const requested = trade.requested_player_ids.map(id => state.players.find(p=>p.id===id)?.name || id).join(", ");
    return '<div class="trade-item"><b>'+esc(from?.name)+' ↔ '+esc(to?.name)+'</b><p>Offer: '+esc(offered || "—")+' · Request: '+esc(requested || "—")+'</p><small>'+esc(trade.status.toUpperCase())+'</small>'+(canRespond?'<button data-trade="'+trade.id+'" data-accept="true">Accept</button><button data-trade="'+trade.id+'" data-accept="false">Decline</button>':'')+'</div>';
  }).join("") || '<p class="hint">No trade proposals yet.</p>';
  $("#trade-inbox").querySelectorAll("[data-trade]").forEach(button => button.addEventListener("click", async () => {
    try {
      const result = await api("/api/auction/rooms/"+roomCode+"/trades/"+button.dataset.trade+"/respond","POST",{participant:manager,accept:button.dataset.accept==="true"});
      renderRoom(result);
    } catch (error) { alert(error.message); }
  }));
}
$("#create-room").addEventListener("submit", async event => {
  event.preventDefault();
  const data = Object.fromEntries(new FormData(event.target));
  for (const key of ["team_count","purse","squad_limit","overseas_limit","bid_timer_seconds"]) data[key] = Number(data[key]);
  data.is_public = data.is_public === "true";
  manager = data.host;
  try {
    const room = await api("/api/auction/rooms","POST",data);
    showRoom(room);
    $("#create-message").textContent = "Room created. Share code "+room.code+" with your managers.";
  } catch (error) { $("#create-message").textContent = error.message; }
});
$("#join-room [name=code]").addEventListener("change", async event => {
  try {
    const room = await api("/api/auction/rooms/"+event.target.value.trim().toUpperCase());
    $("#join-team").innerHTML = room.teams.filter(team => team.owner === "AI Franchise").map(team => '<option value="'+team.id+'">'+esc(team.name)+'</option>').join("") || '<option value="">No franchises available</option>';
  } catch (error) { $("#join-message").textContent = error.message; }
});
$("#join-room").addEventListener("submit", async event => {
  event.preventDefault();
  const data = Object.fromEntries(new FormData(event.target));
  roomCode = data.code.trim().toUpperCase(); manager = data.participant.trim();
  try { showRoom(await api("/api/auction/rooms/"+roomCode+"/join","POST",{participant:manager,team_id:data.team_id})); }
  catch (error) { $("#join-message").textContent = error.message; }
});
$("#start-auction").addEventListener("click", async () => {
  try { showRoom(await api("/api/auction/rooms/"+roomCode+"/start?host="+encodeURIComponent(manager),"POST",{})); }
  catch (error) { setMessage(error.message); }
});
$("#place-bid").addEventListener("click", async () => {
  try {
    const amount = Number($("#bid-amount").value);
    if (!Number.isFinite(amount) || amount <= 0) throw new Error("Enter a valid bid amount.");
    showRoom(await api("/api/auction/rooms/"+roomCode+"/bid","POST",{participant:manager,amount}));
    setMessage("Bid placed. AI franchises will respond automatically.");
  } catch (error) { setMessage(error.message); }
});
$("#advance").addEventListener("click", async () => {
  try { showRoom(await api("/api/auction/rooms/"+roomCode+"/advance?host="+encodeURIComponent(manager),"POST",{})); }
  catch (error) { setMessage(error.message); }
});
$("#skip-player").addEventListener("click", async () => {
  try { showRoom(await api("/api/auction/rooms/"+roomCode+"/skip?host="+encodeURIComponent(manager),"POST",{})); }
  catch (error) { setMessage(error.message); }
});
$("#pass-vote").addEventListener("click", async () => {
  try { showRoom(await api("/api/auction/rooms/"+roomCode+"/pass","POST",{participant:manager,text:"pass"})); }
  catch (error) { setMessage(error.message); }
});
$("#pause-auction").addEventListener("click", async () => {
  try { showRoom(await api("/api/auction/rooms/"+roomCode+"/pause?host="+encodeURIComponent(manager),"POST",{})); }
  catch (error) { setMessage(error.message); }
});
$("#resume-auction").addEventListener("click", async () => {
  try { showRoom(await api("/api/auction/rooms/"+roomCode+"/resume?host="+encodeURIComponent(manager),"POST",{})); }
  catch (error) { setMessage(error.message); }
});
$("#chat-form").addEventListener("submit", async event => {
  event.preventDefault();
  const text = $("#chat-input").value.trim(); if (!text) return;
  try {
    showRoom(await api("/api/auction/rooms/"+roomCode+"/chat","POST",{participant:manager,text}));
    $("#chat-input").value = "";
  } catch (error) { setMessage(error.message); }
});
$("#trade-target").addEventListener("change", () => renderTradeDesk());
$("#propose-trade").addEventListener("click", async () => {
  try {
    const targetTeamId = $("#trade-target").value;
    const offerPlayerIds = [...$("#trade-offer").selectedOptions].map(option => option.value);
    const requestPlayerIds = [...$("#trade-request").selectedOptions].map(option => option.value);
    const updated = await api("/api/auction/rooms/"+roomCode+"/trades","POST",{participant:manager,target_team_id:targetTeamId,offer_player_ids:offerPlayerIds,request_player_ids:requestPlayerIds});
    renderRoom(updated);
    setMessage("Trade proposal sent.");
  } catch (error) { setMessage(error.message); }
});
$("#export-results").addEventListener("click", async () => {
  try {
    const data = await api("/api/auction/rooms/"+roomCode+"/export");
    const blob = new Blob([JSON.stringify(data,null,2)],{type:"application/json"});
    const url = URL.createObjectURL(blob); const anchor = document.createElement("a");
    anchor.href = url; anchor.download = "stumpscore-auction-"+roomCode+".json"; anchor.click(); URL.revokeObjectURL(url);
  } catch (error) { alert(error.message); }
});
$("#poster-export").addEventListener("click", () => {
  const team = myTeam() || state.teams.slice().sort((a,b)=>b.squad.length-a.squad.length)[0];
  if (!team) return;
  const canvas = document.createElement("canvas"); canvas.width = 1400; canvas.height = 1800;
  const ctx = canvas.getContext("2d");
  ctx.fillStyle = "#081b15"; ctx.fillRect(0,0,canvas.width,canvas.height);
  ctx.fillStyle = "#d9b66f"; ctx.font = "700 38px Arial"; ctx.fillText("STUMPSCORE · AUCTION ARENA",90,110);
  ctx.fillStyle = "#ffffff"; ctx.font = "800 76px Arial"; ctx.fillText(team.name,90,235);
  ctx.fillStyle = "#d9b66f"; ctx.font = "600 32px Arial"; ctx.fillText("FINAL SQUAD",90,310);
  ctx.fillStyle = "#ffffff"; ctx.font = "500 28px Arial";
  let y=390;
  team.squad.forEach((id,index)=>{const player=state.players.find(p=>p.id===id);if(!player)return;ctx.fillText(String(index+1).padStart(2,"0")+"   "+player.name+"  ·  "+player.role,100,y);y+=58;});
  ctx.fillStyle = "#d9b66f"; ctx.font = "600 30px Arial";
  ctx.fillText("PURSE LEFT  "+money(team.purse)+"     OVERSEAS  "+team.overseas_count,90,1680);
  const anchor=document.createElement("a");anchor.download="stumpscore-squad-"+team.short_name+".png";anchor.href=canvas.toDataURL("image/png");anchor.click();
});
$("#copy-code").addEventListener("click", async () => {
  try { await navigator.clipboard.writeText(roomCode); $("#copy-code").textContent = "Copied ✓"; }
  catch { setMessage("Room code: "+roomCode); }
});
$("#new-auction").addEventListener("click", () => location.reload());
async function loadRooms() {
  try {
    const rooms = await api("/api/auction/rooms");
    $("#rooms-list").innerHTML = rooms.length ? rooms.map(room => '<div class="room-item"><span><b>'+esc(room.name)+'</b><br><small>'+room.code+' · '+room.mode+' · '+room.status+'</small></span><button data-room="'+room.code+'">View room</button></div>').join("") : "No active public rooms yet.";
    $("#rooms-list").querySelectorAll("[data-room]").forEach(button => button.addEventListener("click", async () => {
      try { showRoom(await api("/api/auction/rooms/"+button.dataset.room)); }
      catch (error) { alert(error.message); }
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
function loadRoomFromQuery() {
  const code = new URLSearchParams(location.search).get("room");
  if (code) api("/api/auction/rooms/"+code).then(showRoom).catch(() => {});
}
if (!timerLoop) timerLoop = setInterval(updateTimer,250);
loadRooms(); loadPlayers(); loadRoomFromQuery();
