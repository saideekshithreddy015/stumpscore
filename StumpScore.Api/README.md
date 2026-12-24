# StumpScore API

ASP.NET Core 8 Web API built with C#.

## Local development

```bash
dotnet restore
dotnet run
```

The application serves the StumpScore web client from `wwwroot`, exposes REST endpoints under `/api`, and publishes match score updates through SignalR at `/hubs/matches`.

Configure `SPORTMONKS_API_TOKEN` as an environment variable to enable provider-backed professional cricket data. Never commit secrets.


## Auction Arena

The original StumpScore Auction Arena is available at `/auction.html` and is built into the ASP.NET Core application.

### Game modes and formats

- **Solo:** one human manager competes against AI-controlled franchises.
- **Multiplayer:** managers join a shared room using its invite code.
- **Mega Auction:** configurable squad size, team purse and overseas-player quota.
- **11-Classic:** fixed 11-player squad format.
- **5-Sprint:** compact five-player auction format.

### Auction features

- Randomized 300-player fictional simulation pool with player role, nationality, batting/bowling style, base price and rating.
- Live bidding with server-side bid validation, bid increments and deadlines.
- AI franchise bidding and automatic lot settlement.
- SignalR room updates, reconnect refresh and server-clock synchronization.
- Team purse and squad tracking, overseas limits and minimum purse reserve.
- Bid history, room activity, participant chat and pass voting.
- Host pause/resume/finish controls.
- Manager-to-manager player trade proposals and acceptance.
- Squad balance reports, result export and optional Groq AI Scout.

### Configuration

Auction state is stored separately from local match data. Local development defaults to SQLite (`AUCTION_DB_PATH` and `STUMPSCORE_DB_PATH`). Production requires two separate persistent PostgreSQL databases: `DATABASE_URL` for local matches and `AUCTION_DATABASE_URL` for Auction Arena. PostgreSQL URLs in Neon format (`postgresql://...`) are supported. Keep both values in the hosting provider’s secret environment settings; never commit them.

The AI Scout is optional. To enable it, configure `GROQ_API_KEY` as a server-side environment secret. You may optionally set `GROQ_MODEL`; the default model identifier is configured by the application. Never expose provider keys in frontend code or commit them to Git.

### Important data note

The auction pool is generated fictional simulation data, not an official IPL/league player registry, current roster, verified performance database or real-world valuation source. Real-player pools and player photographs require a separately licensed, maintained data source. Squad ratings are game analysis, not predictions of actual team performance.

### Local auction testing

1. Start the application with `dotnet run`.
2. Open `/auction.html`.
3. Create a Solo room to test AI bidding, or create a Multiplayer room and join it from another browser/device with the room code.
4. For multiplayer, assign a different franchise to each manager before the host starts the auction.
5. Complete the auction to review squad analysis, export results and (if configured) run AI Scout.

Room access uses a server-generated 256-bit participant token. Only its SHA-256 hash is stored; the raw token is returned once when a room is created or joined and held in the current browser tab. All room mutations validate the token, participant identity and host-only permissions; SignalR connections also require the token. Tokens expire after 30 days. Rooms created before token enforcement must be recreated. This is room-level access control, not account-backed identity or recovery; production competitive events still need user accounts, revocation/recovery flows, abuse monitoring and operational review.


## Local match scoring security

Creating a local match returns a one-time scoring token. Only that browser session can submit deliveries; other viewers can still open a read-only scorecard and receive live updates. The scoring token is hashed in the database and expires after 30 days. If the creating browser session is lost, create a new match to regain scoring access. Matches created before scoring-token enforcement remain read-only.

The current local scorer is an MVP first-innings scorebook. It does not yet provide full player registration, ball-by-ball dismissal types, batting/bowling cards, innings two/target management or tournament administration.

## Production database setup

Set both `DATABASE_URL` and `AUCTION_DATABASE_URL` to separate PostgreSQL databases before deploying the .NET service. SQLite remains available for local development and automated tests; production startup deliberately fails if persistent PostgreSQL connections are missing.
