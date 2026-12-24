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

- Worldwide real-player catalogue loaded from Sportmonks, including player identity, country, role, batting/bowling styles and provider photos where available.
- IPL historical season selector covering 2008–2027 with season-specific franchise eras, team counts, squad limits, overseas quotas, purse values and native USD/INR display.
- Historical 2018–2027 replays load real sold-player lots and the retained/carried/drafted/traded contract rows available in the source. Official retention counts can exceed the performance dataset rows in some seasons (2019–2024); the room displays this coverage gap rather than inventing missing squad members. Franchise-specific pre-auction purses are applied; official 2025–2027 RTM-card balances are included.
- Eligible 2018 and 2025 historical players can trigger an 8-second Right-to-Match window. Human franchise managers can match through a token-protected action; AI franchises may exercise eligible RTM cards.
- Historical archive exposes sold-player bid histories, winning franchise, sale price, RTM result, contract/acquisition type and season performance where the source provides it.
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

### Historical data coverage and attribution

- **2008–2017:** season rules, franchise eras, purse/currency presets and record-buy summaries are included. Complete player-by-player sold/unsold registers and bid histories are not yet integrated for these seasons; their replays use the current real Sportmonks catalogue under the historical season rules.
- **2018–2027:** the bundled archive includes 621 player identity records, 2,237 player-season contract/performance rows and 1,944 franchise bidding rows. The source bidding file covers sold players, not every unsold player on the shortlist. Retained/carried/drafted/traded players are preloaded for the season; sold-player records form the auction lots.
- **Reserve prices:** official base prices are present in the source for 2027. For 2018–2026, the dataset does not provide base prices, so the replay uses a clearly labelled ₹20 lakh StumpScore game base. Early USD-era replays use simulation reserve tiers. These are not represented as official historical reserve prices.
- **Scout ratings:** for 2019–2027, the game scout score can use prior-season IPL statistics where available; missing prior-season stats receive a neutral game score. It is not an official player rating.
- **Live player pool:** Sportmonks player availability and photos depend on the connected subscription and provider catalogue. The application refuses to create an auction with fictional fallback players when the live catalogue is unavailable.
- **Historical replays are StumpScore simulations**, not official IPL events or exact reproductions of every administrative exception.

The historical player dataset is adapted from **iplt20players.com (2026), IPL auction dataset 2018–2027, version 1**, under CC BY 4.0. See [IPL-AUCTION-DATA-ATTRIBUTION.md](../IPL-AUCTION-DATA-ATTRIBUTION.md) and [IPL-AUCTION-HISTORY-SOURCES.md](../IPL-AUCTION-HISTORY-SOURCES.md) for source links, attribution and coverage limits. Cricsheet-derived performance metrics retain Cricsheet ODC-BY attribution.

Auction valuations and AI squad verdicts are game mechanics, not official player valuations, official team rankings or predictions of actual team performance.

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
