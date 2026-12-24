const $ = selector => document.querySelector(selector);
let state = null, roomCode = null, manager = "", participantToken = "", hub = null, connectedRoom = null, timerLoop = null, serverOffsetMs = 0, playerPage = 1, playerHasMore = false, playerLoading = false;
const esc = value => String(value ?? "").replace(/[&<>"']/g, ch => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[ch]));
const money = value => "₹" + (Number(value || 0) / 100).toLocaleString("en-IN", {minimumFractionDigits:2, maximumFractionDigits:2}) + " Cr";
async function api(path, method = "GET", body) {
  const headers = body ? {"Content-Type":"application/json"} : {};
  if (participantToken) headers["X-Auction-Participant-Token"] = participantToken;
  const response = await fetch(path, { method, headers, body: body ? JSON.stringify(body) : undefined });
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
function renderLive() {
  const player = state.players[state.current_player_index];
  if (!player) return;
  $("#player-number").textContent = "PLAYER " + String(state.current_player_index + 1).padStart(2, "0") + " / " + state.players.length;
  $("#player-card").innerHTML = '<div class="eyebrow">REAL PLAYER PROFILE · '+esc(player.country.toUpperCase())+'</div>'+playerPortrait(player)+'<h2>'+esc(player.name)+'</h2><p>'+esc(player.role)+' · '+esc(player.batting_style)+' batter · '+esc(player.bowling_style)+' bowling</p><div class="player-tags"><span>GAME BASE '+money(player.base_price)+'</span><span>GAME SCOUT SCORE '+player.rating+'/100</span><span>'+esc(player.country)+'</span><span>'+(player.country === "India" ? "DOMESTIC" : "OVERSEAS")+'</span></div>';
  $("#current-bid").innerHTML = money(state.current_bid).replace(" Cr", " <small>Cr</small>");
  const leader = state.teams.find(team => team.id === state.highest_bid_team_id);
  $("#bid-leader").textContent = leader ? "Leading: " + leader.name : "Waiting for the opening bid";
  const minimum = state.current_bid ? state.current_bid + increment(state.current_bid) : player.base_price;
  $("#bid-amount").min = (minimum / 100).toFixed(2);
  $("#bid-amount").step = (increment(state.current_bid || player.base_price) / 100).toFixed(2);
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
$("#place-bid").addEventListener("click", async () => {
  const amount=Number($("#bid-amount").value) * 100;
  if(!roomCode || !manager || !Number.isFinite(amount) || amount<=0) return setMessage("Enter a valid bid amount.");
  try {
    renderRoom(await api("/api/auction/rooms/"+roomCode+"/bid","POST",{participant:manager,amount}));
    $("#bid-amount").value="";
    setMessage("Bid placed.");
  } catch(error) { setMessage(error.message); }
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
