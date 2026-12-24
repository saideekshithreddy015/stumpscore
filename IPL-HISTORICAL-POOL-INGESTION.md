# IPL Historical Auction Pool Ingestion Register

This register tracks source discovery separately from in-app readiness. A season is **not playable** until its exact final auction list and its pre-auction retained/traded roster have been ingested as a validated `auction_pools` snapshot. A source URL or aggregate player count alone does not make a season complete.

## Required snapshot contract

Each season snapshot in `wwwroot/data/ipl-auction-history.json` must include:

- `season`, `verified: true`, `completeness: "complete"`
- `entrants[]`: every player on the final auction list, with a stable season-local key, exact name, nationality, role, reserve/base price, capped status, auction set/order where published, and any official withdrawal/ineligibility state.
- `retained[]`: every player carried into that season before the auction, with the correct franchise and contract/purse deduction where documented.
- Source URLs and source notes for the final list and each franchise roster/retention/trade state.
- Explicit reconciliation: entrants and retained players must not overlap; withdrawals are not silently re-added; the final entrant count must match the primary source.

The game may enrich an already eligible historical player with a portrait/provider ID. A modern player catalogue must never determine historical eligibility. Simulated bids and results are game state, not historical IPL results.

## Source discovery by season

| Season | Primary/credible list evidence located | Published final pool count | Pre-auction roster evidence | In-app snapshot |
|---|---|---:|---|---|
| 2008 | Contemporary auction coverage and reconstructed public auction table; original official final-list file not located | 77 signed up / 75 auctioned reported in secondary archive | Team contracts and signings need franchise-by-franchise reconciliation | Not ready |
| 2009 | Guardian/Rediff published 114-name auction-interest/final-list reporting; verify against primary auction records | 114 reported | Retentions and transfers need reconciliation | Not ready |
| 2010 | NDTV published complete 67-player auction list; Rediff published 51-player international shortlist at an earlier stage | 67 | Franchise roster and replacement signings need reconciliation | Not ready |
| 2011 | ESPNcricinfo-hosted final auction-list PDF dated 24 Dec 2010 | Source PDF list; count not yet independently reconciled | Four-player retention plus new-franchise roster data required | Not ready |
| 2012 | Official IPL/BCCI list of 144 players | 144 | Official retained/new-team picks and franchise rosters need structured ingestion | Not ready |
| 2013 | Official IPL release reports 108-player auction list; page also describes a 101-player sub-list | 108 reported | Retained squads and contract movements need reconciliation | Not ready |
| 2014 | Official IPL complete set-wise list | 514 | Official retention/RTM allocation and roster state need ingestion | Not ready |
| 2015 | BCCI annual report confirms 349 players featured; retention/release announcement located | 349 | Official retention and release records located; released does not automatically mean auction-registered | Not ready |
| 2016 | Official IPL confirms 351-player auction pool; retained/released lists located | 351 | Full franchise roster snapshot still needs structured validation | Not ready |
| 2017 | Official IPL complete set-wise auction list located | Count not yet reconciled in this register | Official releases and squad carry-over need structured validation | Not ready |
| 2018 | Official IPL complete 578-player auction list | 578 | Mega-auction retentions/RTM need structured ingestion | Not ready |
| 2019 | Official IPL complete list and official 346-player announcement | 346 | Retained squad and released-player eligibility need validation | Not ready |
| 2020 | Official IPL announcement and complete-list link; 332-player final list | 332 | Franchise roster state needs structured ingestion | Not ready |
| 2021 | Official IPL announcement and complete-list link; 292-player final list | 292 | Franchise roster state needs structured ingestion | Not ready |
| 2022 | Official IPL complete 590-player list | 590 | Official retained/new-team picks and mega-auction roster need ingestion | Not ready |
| 2023 | Official IPL final list announcement: 405 players (369 initial shortlist + 36 team requests) | 405 | Retained squad and trades need structured ingestion | Not ready |
| 2024 | Official IPL final list announcement: 333 players | 333 | Retained squad and trade state need structured ingestion | Not ready |
| 2025 | Official IPL final list announcement: 574 players | 574 | Official 2025 mega-auction retention and RTM snapshot needs ingestion | Not ready |
| 2026 | Official IPL final list announcement: 350 players | 350 | Official 2026 retention and trade records need ingestion | Not ready |
| 2027 | Official IPL final list announcement: 282 players; updated final auction-list PDF located | 282 | Official 2027 retention and trade announcements located; final pre-auction franchise state needs ingestion | Not ready |

## Source URLs

- 2008 reconstructed auction table: https://en.wikipedia.org/wiki/List_of_2008_Indian_Premier_League_auctions_and_personnel_signings
- 2009 list reporting: https://www.theguardian.com/sport/2009/feb/03/indian-premier-league-auction-list
- 2010 auction list: https://sports.ndtv.com/cricket/ipl-auction-list-1593398
- 2011 final list PDF: https://p.imgci.com/db/DOWNLOAD/0000/0077/IPL_2011_Auction_List.pdf
- 2012 official list: https://www.bcci.tv/news/article/ipl-player-auction-list-released
- 2013 official list: https://www.iplt20.com/news/article/clarke-ponting-top-2013-player-auction-list
- 2014 official list: https://www.iplt20.com/news/article/list-of-players-featuring-in-2014-pepsi-ipl-player-auction
- 2015 BCCI annual report: https://documents.bcci.tv/documents/bcci/documents/1638362170_BCCI%20Annual%20Report%202014-15.pdf
- 2015 retention/release announcement: https://www.iplt20.com/news/article/123-players-retained-5-traded-across-teams-for-pepsi-ipl-2015-season
- 2016 auction pool summary: https://www.iplt20.com/news/article/a-total-of-94-players-sold-at-the-vivo-ipl-player-auction
- 2017 official list: https://www.iplt20.com/news/article/vivo-ipl-player-auction-2017
- 2018 official list: https://www.iplt20.com/news/article/vivo-ipl-2018-player-auction-list-announced
- 2019 official list: https://www.iplt20.com/news/article/complete-list-of-vivo-ipl-2019-player-auction
- 2020 official list: https://www.iplt20.com/news/article/vivo-ipl-2020-player-auction-list-announced
- 2021 official list: https://www.iplt20.com/news/article/vivo-ipl-2021-player-auction-list-announced
- 2022 official list: https://www.iplt20.com/news/article/ipl-2022-player-auction-list-announced
- 2023 official list: https://www.iplt20.com/news/article/tata-ipl-2023-player-auction-list-announced
- 2024 official list: https://www.iplt20.com/news/article/ipl-2024-player-auction-list-announced
- 2025 official list: https://www.iplt20.com/news/article/tata-ipl-2025-player-auction-list-announced
- 2026 official list: https://www.iplt20.com/news/article/tata-ipl-2026-player-auction-list-announced
- 2026 official retained-squad/purse summary: https://www.iplt20.com/news/article/tata-ipl-2026-player-retentions-announced
- 2027 official retained-squad/purse summary: https://www.iplt20.com/news/article/tata-ipl-2027-player-retentions-announced
- 2027 official list: https://www.iplt20.com/news/article/tata-ipl-2027-player-auction-list-announced
- 2027 updated final auction-list PDF: https://www.iplt20.com/cms/files/jot2qw8s50z1/1C2rzkzPKzoAooxX6DUxJ2/315745fb3787fc1463c336b0e14e108b/TATA_IPL_2027_Auction_List_15th_December.pdf

## Validation policy

Do not mark a season ready from a sold-player dataset, a registration register, a shortlist count, a media article's top-buys list, or a current squad page alone. For mini auctions, the exact auction entrant list and the complete pre-auction roster are both mandatory. For mega auctions, retention and RTM rules must be represented separately from the auction entrant list. If a primary source is unavailable or contradictory, keep the season disabled and document the gap instead of guessing.
