# StumpScore 🏏

**Every ball has a story.** StumpScore is a cricket hub concept bringing professional cricket discovery and grassroots match scoring together.

## Current MVP

- Responsive cricket-themed web dashboard
- Create local matches with teams, venue and overs
- First-innings scoring for runs, wickets, wides and no-balls
- REST API with FastAPI and interactive API docs
- WebSocket channel for live score updates
- SQLAlchemy persistence (SQLite locally; PostgreSQL through `DATABASE_URL`)
- Copyright notice (All Rights Reserved)

## Stack

- Frontend: HTML, CSS, vanilla JavaScript
- Backend: Python, FastAPI, Pydantic
- Database: SQLAlchemy; SQLite by default, PostgreSQL in production
- Realtime: WebSockets
- Hosting target: Render

## Run locally

```bash
python -m venv .venv
# Windows: .venv\Scripts\activate
# macOS/Linux: source .venv/bin/activate
pip install -r requirements.txt
uvicorn app.main:app --reload
```

Open http://127.0.0.1:8000 and API docs at http://127.0.0.1:8000/docs.

## API

| Method | Endpoint | Purpose |
|---|---|---|
| GET | `/api/health` | Health check |
| GET | `/api/matches` | List local matches |
| POST | `/api/matches` | Create a match |
| GET | `/api/matches/{id}` | Read a match |
| POST | `/api/matches/{id}/deliveries` | Add a delivery |
| WS | `/ws/matches/{id}` | Live score channel |

## Roadmap

1. Harden scoring rules and add automated tests.
2. Add player profiles, team squads, toss, batting/bowling figures and full innings lifecycle.
3. Add tournament creation, fixtures, points tables and player statistics.
4. Integrate a licensed professional-cricket data provider for live international, domestic and league coverage.
5. Add authentication, authorization, audit history and production observability.
6. Add richer analytics: run-rate charts, Manhattan, worm and wagon-wheel visualizations.

## Important MVP limitations

This is an initial portfolio MVP, not yet a production-ready scoring platform. It currently models a single innings per match, has simplified batter/strike handling, and its WebSocket hub is process-local. Before public competition use, the scoring engine needs comprehensive cricket-law edge-case tests, persistent ball-by-ball event records, multi-innings support, user authentication, authorization, and a multi-instance realtime strategy.

Professional live scores/news are not yet integrated. Do not scrape third-party sites; use an authorized provider and comply with its API terms.

## Copyright

Copyright (c) 2026 Deeksh. All rights reserved. See [LICENSE](LICENSE).
