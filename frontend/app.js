const grid=document.querySelector("#matches-grid");
const count=document.querySelector("#match-count");
const form=document.querySelector("#create-form");
const message=document.querySelector("#form-message");
const dialog=document.querySelector("#score-dialog");
const scoreContent=document.querySelector("#score-content");
let socket=null;

function scoreText(score={}){return score.runs===undefined?"Yet to bat":`${score.runs}/${score.wickets??0} <small>(${score.overs??"0.0"} ov)</small>`;}
function renderMatches(matches){
  count.textContent=`${matches.length} match${matches.length===1?"":"es"} on StumpScore`;
  if(!matches.length){grid.innerHTML='<div class="empty">No local matches yet. Create the first one below.</div>';return;}
  grid.innerHTML=matches.map(m=>`<article class="match-card"><div class="match-meta"><span>LOCAL MATCH</span><span class="status">${m.status.toUpperCase()}</span></div><div class="teams">${escapeHtml(m.team_a)} <span class="muted">vs</span> ${escapeHtml(m.team_b)}</div><div class="score-line">${scoreText(m.score)} · ${escapeHtml(m.venue)}</div><button class="card-action" data-match="${m.id}">OPEN SCORECARD ↗</button></article>`).join("");
  grid.querySelectorAll("[data-match]").forEach(b=>b.addEventListener("click",()=>openMatch(b.dataset.match)));
}
function escapeHtml(s=""){return String(s).replace(/[&<>"']/g,c=>({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));}
async function loadMatches(){try{const r=await fetch("/api/matches");if(!r.ok)throw Error();renderMatches(await r.json());}catch{grid.innerHTML='<div class="empty">Could not load matches. Please refresh.</div>';}}
form.addEventListener("submit",async e=>{
  e.preventDefault();message.textContent="Creating your match…";
  const data=Object.fromEntries(new FormData(form));data.overs=Number(data.overs);
  try{const r=await fetch("/api/matches",{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(data)});const body=await r.json();if(!r.ok)throw Error(body.detail||"Could not create match");message.textContent="Match created. Let’s play!";form.reset();await loadMatches();openMatch(body.id);}
  catch(err){message.textContent=err.message;}
});
async function openMatch(id){
  const r=await fetch(`/api/matches/${id}`);if(!r.ok)return;
  const m=await r.json();dialog.dataset.match=id;document.querySelector("#dialog-title").textContent=m.title;renderScore(m);dialog.showModal();
  if(socket)socket.close();const scheme=location.protocol==="https:"?"wss":"ws";socket=new WebSocket(`${scheme}://${location.host}/ws/matches/${id}`);
  socket.onmessage=e=>{const update=JSON.parse(e.data);if(update.match)renderScore(update.match);loadMatches();};
}
function renderScore(m){
  const s=m.score||{};
  scoreContent.innerHTML=`<div class="scoreboard"><div class="muted">${escapeHtml(m.team_a)} batting · ${m.overs} overs</div><div class="big-score">${scoreText(s)}</div><div class="score-details">Run rate: ${s.run_rate??0} · ${escapeHtml(s.striker||"Batter 1")} on strike</div></div><p class="eyebrow">ADD DELIVERY</p><div class="score-tools">${[0,1,2,3,4,6].map(n=>`<button data-runs="${n}">${n} run${n===1?"":"s"}</button>`).join("")}<button class="wicket" data-wicket="true">WICKET</button><button data-extra="wide">WIDE</button><button data-extra="no_ball">NO BALL</button></div><p class="score-details">MVP scorer: runs, wickets, wides and no-balls. Full player/innings management is on the roadmap.</p>`;
  scoreContent.querySelectorAll("[data-runs]").forEach(b=>b.addEventListener("click",()=>sendDelivery({runs:Number(b.dataset.runs)})));
  scoreContent.querySelector("[data-wicket]").addEventListener("click",()=>sendDelivery({wicket:true}));
  scoreContent.querySelectorAll("[data-extra]").forEach(b=>b.addEventListener("click",()=>sendDelivery({extra:b.dataset.extra})));
}
async function sendDelivery(data){const id=dialog.dataset.match;const r=await fetch(`/api/matches/${id}/deliveries`,{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(data)});if(!r.ok){const e=await r.json();alert(e.detail||"Scoring failed");return;}const m=await r.json();renderScore(m);loadMatches();}
dialog.addEventListener("close",()=>{if(socket){socket.close();socket=null;}});
loadMatches();
