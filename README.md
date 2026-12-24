# StumpScore 🏏

**Every ball has a story.** StumpScore brings professional cricket discovery and grassroots match scoring together in one responsive cricket hub.

## Current application

- Responsive cricket dashboard built with HTML, CSS and vanilla JavaScript.
- Local match creation with teams, venue and overs.
- Ball-by-ball first-innings scoring for runs, wickets, wides and no-balls.
- ASP.NET Core 8 Web API written in C#.
- Entity Framework Core with SQLite persistence.
- SignalR real-time score updates for connected match-centre clients.
- Sportmonks Cricket API integration for provider-backed worldwide live scores and fixtures (requires a valid provider token and matching subscription).
- Docker deployment configuration for Render.
- StumpScore Auction Arena: solo auctions against AI franchises and multiplayer auction rooms.
- Live bidding with synchronized SignalR room updates, configurable purse, bid timers, squad limits and overseas-player caps.
- AI franchise bidding with role-aware squad-building strategy, purse discipline and squad verdicts.
- Auction player pool with search, role and country filters; team purse tables, bid history and downloadable JSON results.
- Copyright notice (All Rights Reserved).

## Technology stack

| Layer | Technology |
|---|---|
| Frontend | HTML5, CSS3, JavaScript |
| Backend | C#, ASP.NET Core 8 Minimal APIs |
| Data access | Entity Framework Core |
| Database | SQLite |
| Real-time | ASP.NET Core SignalR |
| External cricket data | Sportmonks Cricket API |
| Deployment | Docker, Render |
| Version control | Git, GitHub |

## Run locally

Requirements: .NET 8 SDK.

```bash
dotnet restore StumpScore.Api/StumpScore.Api.csproj
dotnet run --project StumpScore.Api/StumpScore.Api.csproj
```

Open the local URL printed by ASP.NET Core. Swagger API documentation is available at `/swagger`.

Set `SPORTMONKS_API_TOKEN` in your environment to enable provider-backed worldwide cricket data. Never commit API tokens.

## API

| Method | Endpoint | Purpose |
|---|---|---|
| GET | `/api/health` | Health check |
| GET | `/api/matches` | List local matches |
| POST | `/api/matches` | Create a local match |
| GET | `/api/matches/{id}` | Retrieve a match |
| POST | `/api/matches/{id}/deliveries` | Record a delivery |
| GET | `/api/global/status` | Check cricket provider configuration |
| GET | `/api/global/live` | Retrieve provider live scores |
| GET | `/api/global/fixtures?match_date=YYYY-MM-DD` | Retrieve provider fixtures |
| SignalR | `/hubs/matches?matchId={id}` | Subscribe to score updates |
| GET | `/api/auction/players` | Browse and filter the simulation player pool |
| POST | `/api/auction/rooms` | Create a solo or multiplayer auction |
| GET | `/api/auction/rooms/{code}` | Read auction room state |
| POST | `/api/auction/rooms/{code}/join` | Join a multiplayer franchise |
| POST | `/api/auction/rooms/{code}/bid` | Place a live bid |
| POST | `/api/auction/rooms/{code}/ai-bid` | Request an AI franchise bid |
| GET | `/api/auction/rooms/{code}/analysis` | Review squad ratings and tactical verdicts |
| GET | `/api/auction/rooms/{code}/squads` | Inspect team squads and role balance |
| GET | `/api/auction/rooms/{code}/export` | Download auction results as JSON |
| SignalR | `/hubs/auction?room={code}` | Subscribe to live auction room updates |

## Deployment

The repository includes a root `Dockerfile` and `render.yaml` for the ASP.NET Core service. The existing Render service must use the Docker runtime and the Dockerfile build configuration to run this .NET version. Keep the existing Render service and URL when applying the runtime change.

For persistent SQLite storage on Render, attach a persistent disk mounted at `/var/data`. Without a persistent disk, local database files may be lost when the service is redeployed or its instance is replaced.

## Auction Arena data note\n\nThe initial auction pool is a fictional simulation dataset with sample player names, roles, ratings and base prices. It is not an official IPL roster, verified player-statistics feed or real-world valuation source. Multiplayer room codes are for gameplay coordination; production launch still needs authenticated accounts, secure participant claims, abuse controls and persistent distributed coordination.\n\n## Current MVP limitations

This is a portfolio MVP, not a production-ready scoring or auction system. Match scoring currently models a single innings per match and simplified batter/strike handling. Auction multiplayer uses application-level room coordination and needs authentication, hardened authorization and distributed coordination before public competitive use. A production release needs full cricket-law edge-case tests, persistent delivery-by-delivery event records, multi-innings support, player and bowler figures, authentication and authorization, database migrations, and multi-instance SignalR backplane support.

Worldwide live-score availability depends on Sportmonks API access, subscription coverage and provider uptime. The application does not stream match video.

## Roadmap

1. Harden the scoring engine with automated cricket-rule tests.
2. Add toss, player line-ups, full innings lifecycle and detailed batting/bowling cards.
3. Add team and player profiles, tournaments, fixtures and points tables.
4. Add richer match analytics including run-rate charts, Manhattan and worm graphs.
5. Add secure user accounts, role-based permissions and audit history.

## Copyright

Copyright (c) 2026 Deeksh. All rights reserved. See [LICENSE](LICENSE).
