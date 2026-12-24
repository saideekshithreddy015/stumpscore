# StumpScore 🏏

**Every ball has a story.** StumpScore brings professional cricket discovery, grassroots scorekeeping and franchise auction gameplay together in one responsive cricket hub.

## Features

### Cricket centre
- Responsive dashboard for worldwide cricket and local fixtures.
- Sportmonks Cricket API integration for verified live scores and date-based fixtures (requires a valid token and subscription coverage).
- Local match creation with team names, venue and overs.
- Real-time local scorecard updates through ASP.NET Core SignalR.
- Local scorer supports runs, wickets, wides, no-balls, byes and leg-byes.
- Read-only scorecards for viewers; scoring access is restricted to the match creator's browser session.

### Auction Arena
- Solo auctions against AI franchises and multiplayer auction rooms.
- Mega, Classic XI and Sprint 5 formats.
- Live bidding, server-side validation, synchronized timers and SignalR updates.
- Team purse management, squad limits, overseas-player quotas and AI franchise bidding.
- Chat, pass voting, manager-to-manager trades, squad analysis and AI Scout (optional Groq key).
- Downloadable auction results and PNG squad posters.
- 300-player fictional simulation pool; not an official league roster or verified player-statistics feed.

## Technology stack

| Layer | Technology |
|---|---|
| Frontend | HTML5, CSS3, JavaScript |
| Backend | C#, ASP.NET Core 8 Minimal APIs |
| Data access | Entity Framework Core |
| Local development / tests | SQLite |
| Production storage | PostgreSQL |
| Real-time | ASP.NET Core SignalR |
| Professional cricket data | Sportmonks Cricket API |
| Optional AI Scout | Groq API |
| Deployment | Docker, Render |
| CI | GitHub Actions (.NET build/tests + JavaScript checks) |
| Version control | Git, GitHub |

## Run locally

Requirements: .NET 8 SDK.

```bash
dotnet restore StumpScore.Api/StumpScore.Api.csproj
dotnet run --project StumpScore.Api/StumpScore.Api.csproj
```

Open the local URL printed by ASP.NET Core. Swagger API documentation is available at `/swagger`.

Set `SPORTMONKS_API_TOKEN` to enable provider-backed worldwide cricket data. Set `GROQ_API_KEY` to enable the optional AI Scout. Never commit secrets.

Local development defaults to SQLite. Production requires two separate PostgreSQL databases:
- `DATABASE_URL` — local match and scorebook data.
- `AUCTION_DATABASE_URL` — auction rooms, participants and state.

Both accept Neon PostgreSQL connection URLs. Production startup intentionally refuses to use ephemeral SQLite storage.

## Important security model

- Auction room creation and joining issue a random 256-bit participant token. Only the SHA-256 hash is stored. The raw token is returned once and kept in the current browser tab.
- Auction mutations validate the participant token and identity; host-only operations require the host token. Auction SignalR connections also require a valid room token.
- Local match creation issues a separate scoring token. Only its holder can record deliveries; other viewers receive a read-only scorecard.
- Tokens expire after 30 days. Losing the creating browser session means creating a new room or match to regain access.
- This is room/match-level access control, not account-backed identity. Account login, token recovery/revocation, moderation and audit history remain future work.

## API highlights

| Method | Endpoint | Purpose |
|---|---|---|
| GET | `/api/health` | Health check |
| GET | `/api/matches` | List local matches |
| POST | `/api/matches` | Create a local match and issue a scoring token |
| GET | `/api/matches/{id}` | Retrieve a match |
| POST | `/api/matches/{id}/deliveries` | Record a delivery (requires `X-Scoring-Token`) |
| GET | `/api/global/status` | Check cricket provider configuration |
| GET | `/api/global/live` | Retrieve provider live scores |
| GET | `/api/global/fixtures?match_date=YYYY-MM-DD` | Retrieve provider fixtures |
| GET | `/api/auction/players` | Browse the real worldwide player catalogue |
| GET | `/api/auction/ipl/seasons` | Get historical IPL season rules and purse presets |
| GET | `/api/auction/ipl/history/{season}` | Get historical sold-player bids, contracts and season data |
| POST | `/api/auction/rooms` | Create an auction room and issue a host token |
| POST | `/api/auction/rooms/{code}/join` | Join a multiplayer room and issue a participant token |
| POST | `/api/auction/rooms/{code}/bid` | Place a live bid (requires participant token) |
| POST | `/api/auction/rooms/{code}/rtm` | Exercise an eligible Right-to-Match card (requires participant token) |
| GET | `/api/auction/rooms/{code}/analysis` | Review squad ratings and tactical verdicts |
| GET | `/api/auction/rooms/{code}/export` | Download auction results as JSON |
| SignalR | `/hubs/matches?matchId={id}` | Subscribe to read-only score updates |
| SignalR | `/hubs/auction?room={code}` | Subscribe with a valid participant token |

## Current MVP boundaries

- The local scorer currently models one innings per match. Full player line-ups, dismissal types, batting/bowling cards, second innings and target management are not complete.
- Auction player data is fictional simulation data, not official IPL/league rosters or verified statistics.
- Public professional match coverage depends on Sportmonks subscription access and provider uptime. StumpScore does not stream match video.
- Multi-instance SignalR coordination, account-backed identity, token recovery, formal database migrations and broader abuse monitoring remain production-hardening tasks.

## Deployment

The repository includes a root `Dockerfile` and `render.yaml`. The existing Render service currently still uses its previous Python runtime. A Render Blueprint plan has been prepared to adopt the existing service and switch it to Docker while preserving its service identity and URL; it has not been applied yet.

The .NET production deployment requires the two PostgreSQL connection secrets above. Do not deploy the Docker runtime until both databases are configured. The live service must not be described as migrated until its Docker deployment and `/api/health` check are verified.

## CI

GitHub Actions runs:
- .NET restore and build.
- .NET unit and API integration tests for token security and local innings scoring.
- JavaScript syntax checks for both frontend scripts.
- Auction Arena UI wiring and API field-contract checks.

## Copyright

Copyright (c) 2026 Deeksh. All rights reserved. See [LICENSE](LICENSE).
