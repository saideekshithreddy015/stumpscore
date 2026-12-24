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

Auction state is stored separately from local match data in SQLite. Set `AUCTION_DB_PATH` to change its database file; the default is `/var/data/stumpscore-auction.db`.

The AI Scout is optional. To enable it, configure `GROQ_API_KEY` as a server-side environment secret. You may optionally set `GROQ_MODEL`; the default model identifier is configured by the application. Never expose provider keys in frontend code or commit them to Git.

### Important data note

The auction pool is generated fictional simulation data, not an official IPL/league player registry, current roster, verified performance database or real-world valuation source. Real-player pools and player photographs require a separately licensed, maintained data source. Squad ratings are game analysis, not predictions of actual team performance.

### Local auction testing

1. Start the application with `dotnet run`.
2. Open `/auction.html`.
3. Create a Solo room to test AI bidding, or create a Multiplayer room and join it from another browser/device with the room code.
4. For multiplayer, assign a different franchise to each manager before the host starts the auction.
5. Complete the auction to review squad analysis, export results and (if configured) run AI Scout.

The room code acts as the current invite credential. Share private-room codes only with intended participants. A production release should add account-backed participant authentication, stronger room authorization and automated integration tests before handling public competitive events.
