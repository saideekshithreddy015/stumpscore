from datetime import datetime, timezone, date
import os
import json
import urllib.parse
import urllib.request
import urllib.error
import asyncio
from typing import Literal
from uuid import uuid4

from fastapi import FastAPI, Depends, HTTPException, WebSocket, WebSocketDisconnect
from fastapi.middleware.cors import CORSMiddleware
from fastapi.staticfiles import StaticFiles
from pydantic import BaseModel, Field
from sqlalchemy import String, Integer, DateTime, JSON, select
from sqlalchemy.orm import Mapped, mapped_column, Session

from .database import Base, engine, get_db
from .scoring import Innings, apply_delivery

app = FastAPI(
    title="StumpScore API",
    version="0.1.0",
    description="A cricket hub for professional match discovery and grassroots live scoring."
)
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"], allow_credentials=False,
    allow_methods=["*"], allow_headers=["*"]
)

class Match(Base):
    __tablename__ = "matches"
    id: Mapped[str] = mapped_column(String(36), primary_key=True, default=lambda: str(uuid4()))
    title: Mapped[str] = mapped_column(String(120))
    team_a: Mapped[str] = mapped_column(String(80))
    team_b: Mapped[str] = mapped_column(String(80))
    venue: Mapped[str] = mapped_column(String(120), default="Local ground")
    overs: Mapped[int] = mapped_column(Integer, default=20)
    status: Mapped[str] = mapped_column(String(20), default="upcoming")
    score: Mapped[dict] = mapped_column(JSON, default=dict)
    created_at: Mapped[datetime] = mapped_column(DateTime, default=lambda: datetime.now(timezone.utc))

# Register all ORM models before creating their tables.
Base.metadata.create_all(bind=engine)

class MatchCreate(BaseModel):
    team_a: str = Field(min_length=1, max_length=80)
    team_b: str = Field(min_length=1, max_length=80)
    venue: str = Field(default="Local ground", max_length=120)
    overs: int = Field(default=20, ge=1, le=50)

class DeliveryCreate(BaseModel):
    runs: int = Field(default=0, ge=0, le=6)
    extra: Literal["none", "wide", "no_ball", "bye", "leg_bye"] = "none"
    wicket: bool = False

class MatchHub:
    def __init__(self):
        self.connections: dict[str, set[WebSocket]] = {}
    async def connect(self, match_id: str, ws: WebSocket):
        await ws.accept()
        self.connections.setdefault(match_id, set()).add(ws)
    def disconnect(self, match_id: str, ws: WebSocket):
        self.connections.get(match_id, set()).discard(ws)
    async def broadcast(self, match_id: str, payload: dict):
        stale = []
        for ws in self.connections.get(match_id, set()):
            try:
                await ws.send_json(payload)
            except Exception:
                stale.append(ws)
        for ws in stale:
            self.disconnect(match_id, ws)

hub = MatchHub()
innings_state: dict[str, Innings] = {}

@app.get("/api/health")
def health():
    return {"status": "ok", "service": "stumpscore", "version": app.version}

SPORTMONKS_BASE = "https://cricket.sportmonks.com/api/v2.0"

def _sportmonks_request(path: str, params: dict | None = None):
    token = os.getenv("SPORTMONKS_API_TOKEN")
    if not token:
        return None
    query = {"api_token": token}
    query.update(params or {})
    url = f"{SPORTMONKS_BASE}/{path.lstrip('/')}?{urllib.parse.urlencode(query)}"
    request = urllib.request.Request(url, headers={"Accept": "application/json", "User-Agent": "StumpScore/1.0"})
    try:
        with urllib.request.urlopen(request, timeout=12) as response:
            return json.loads(response.read().decode("utf-8"))
    except urllib.error.HTTPError as exc:
        if exc.code in (401, 403):
            raise HTTPException(502, "The cricket data provider rejected the API token. Check the Render secret and provider subscription.")
        raise HTTPException(502, f"Cricket data provider returned HTTP {exc.code}.")
    except (urllib.error.URLError, TimeoutError, json.JSONDecodeError):
        raise HTTPException(502, "Worldwide cricket data is temporarily unavailable. Please try again shortly.")

@app.get("/api/global/status")
def global_cricket_status():
    return {
        "provider": "Sportmonks Cricket API",
        "configured": bool(os.getenv("SPORTMONKS_API_TOKEN")),
        "message": "Worldwide live scores are ready to connect." if os.getenv("SPORTMONKS_API_TOKEN") else "Add SPORTMONKS_API_TOKEN in Render to activate verified worldwide live scores."
    }

@app.get("/api/global/live")
async def global_live_scores():
    payload = await asyncio.to_thread(_sportmonks_request, "livescores", {
        "include": "localteam,visitorteam,league,venue,runs,battings,bowlings,lineup"
    })
    if payload is None:
        return {"configured": False, "provider": "Sportmonks Cricket API", "data": []}
    return {"configured": True, "provider": "Sportmonks Cricket API", "data": payload.get("data", []), "pagination": payload.get("meta", {}).get("pagination")}

@app.get("/api/global/fixtures")
async def global_fixtures(match_date: date):
    day = match_date.isoformat()
    payload = await asyncio.to_thread(_sportmonks_request, "fixtures", {
        "filter[starts_between]": f"{day},{day}",
        "include": "localteam,visitorteam,league,venue,runs"
    })
    if payload is None:
        return {"configured": False, "provider": "Sportmonks Cricket API", "data": []}
    return {"configured": True, "provider": "Sportmonks Cricket API", "data": payload.get("data", []), "pagination": payload.get("meta", {}).get("pagination")}

@app.get("/api/matches")
def list_matches(db: Session = Depends(get_db)):
    matches = db.scalars(select(Match).order_by(Match.created_at.desc())).all()
    return [serialize_match(m) for m in matches]

@app.post("/api/matches", status_code=201)
def create_match(payload: MatchCreate, db: Session = Depends(get_db)):
    if payload.team_a.strip().lower() == payload.team_b.strip().lower():
        raise HTTPException(422, "Teams must have different names.")
    match = Match(
        title=f"{payload.team_a.strip()} vs {payload.team_b.strip()}",
        team_a=payload.team_a.strip(), team_b=payload.team_b.strip(),
        venue=payload.venue.strip() or "Local ground", overs=payload.overs,
        status="live", score={}
    )
    db.add(match)
    state = Innings(total_overs=payload.overs)
    innings_state[match.id] = state
    match.score = state.snapshot()
    db.commit()
    db.refresh(match)
    return serialize_match(match)

@app.get("/api/matches/{match_id}")
def get_match(match_id: str, db: Session = Depends(get_db)):
    match = db.get(Match, match_id)
    if not match:
        raise HTTPException(404, "Match not found.")
    return serialize_match(match)

@app.post("/api/matches/{match_id}/deliveries")
async def score_delivery(match_id: str, payload: DeliveryCreate, db: Session = Depends(get_db)):
    match = db.get(Match, match_id)
    if not match:
        raise HTTPException(404, "Match not found.")
    state = innings_state.get(match_id)
    if state is None:
        state = Innings(total_overs=match.overs)
        state.__dict__.update({k:v for k,v in (match.score or {}).items() if k in state.__dict__})
        innings_state[match_id] = state
    try:
        snapshot = apply_delivery(state, payload.runs, payload.extra, payload.wicket)
    except ValueError as exc:
        raise HTTPException(409, str(exc))
    match.score = snapshot
    match.status = state.status
    db.commit()
    await hub.broadcast(match_id, {"type": "score_update", "match": serialize_match(match)})
    return serialize_match(match)

@app.websocket("/ws/matches/{match_id}")
async def match_socket(ws: WebSocket, match_id: str):
    await hub.connect(match_id, ws)
    try:
        while True:
            await ws.receive_text()
    except WebSocketDisconnect:
        hub.disconnect(match_id, ws)

def serialize_match(match: Match):
    return {
        "id": match.id, "title": match.title, "team_a": match.team_a,
        "team_b": match.team_b, "venue": match.venue, "overs": match.overs,
        "status": match.status, "score": match.score or {},
        "created_at": match.created_at.isoformat() if match.created_at else None
    }

app.mount("/", StaticFiles(directory="frontend", html=True), name="frontend")
