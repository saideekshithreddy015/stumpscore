# IPL Auction History — source register and coverage

StumpScore's IPL mode separates **historical rules**, **historical roster/auction records**, and **simulation-only values**. A missing source field is never silently represented as an official fact.

## Official IPL/BCCI sources

- IPL 2027 auction overview: https://www.iplt20.com/auction/2027
- IPL 2027 auction list announcement: https://www.iplt20.com/news/article/tata-ipl-2027-player-auction-list-announced
- IPL 2027 retention list, franchise purses, retained-player counts and available slots: https://www.iplt20.com/news/article/tata-ipl-2027-player-retentions-announced
- IPL 2026 auction overview: https://www.iplt20.com/auction/2026
- IPL 2026 retention list, franchise purses and available slots: https://www.iplt20.com/news/article/tata-ipl-2026-player-retentions-announced
- IPL 2025 auction overview: https://www.iplt20.com/auction/2025
- IPL 2025 retention rules, franchise purses, RTM counts and retained players: https://www.iplt20.com/news/article/tata-ipl-2025-player-retentions-list-announced
- IPL 2024 auction overview: https://www.iplt20.com/auction/2024
- IPL 2023 auction overview: https://www.iplt20.com/auction/2023
- IPL 2022 auction overview, sold/unsold, team purse and top buys: https://www.iplt20.com/auction/2022
- IPL 2021 auction overview, sold/unsold, team purse and top buys: https://www.iplt20.com/auction/2021
- IPL 2018 player policy (retention/RTM composition, salary caps and minimum spend): https://www.iplt20.com/news/article/ipl-player-policies-declared-for-2018-season
- 2011 purse and retention-rule context: https://www.business-standard.com/article/companies/ipl-council-decides-fees-formats-for-next-three-seasons-110090600069_1.html
- 2009 auction rules and USD 2 million team fee cap: https://www.cricbuzz.com/cricket-news/8804/ipl-unveils-trading-and-recruitment-rules-cricbuzzcom
- 2010 increase to USD 7 million franchise purse: https://www.rediff.com/cricket/report/ipl-body-raises-auction-cap-for-each-franchisee/20100323.htm
- 2009 top reserve prices and USD 2 million purse: https://www.indiatoday.in/latest-headlines/story/pietersen-clarke-have-costliest-base-price-at-ipl-auction-38739-2009-02-02
- BCCI annual report 2014–15, including the 2008 first-auction minimum-spend reference: https://documents.bcci.tv/documents/bcci/documents/1638362170_BCCI%20Annual%20Report%202014-15.pdf

## Player-level dataset (2018–2027)

The bundled `wwwroot/data/ipl-auction-history.json` is adapted from iplt20players.com (2026), IPL auction dataset 2018–2027, version 1.

- Dataset page: https://iplt20players.com/data
- DOI: https://doi.org/10.5281/zenodo.25362035
- Licence: CC BY 4.0: https://creativecommons.org/licenses/by/4.0/
- Original source list: IPLT20.com, Cricbuzz, Cricsheet and Wikidata.
- Cricsheet-derived performance metrics retain Cricsheet ODC-BY attribution.

The dataset provides 621 player identity records, 2,237 player-season contract/performance records and 1,944 franchise bidding rows. Bidding rows cover players sold, not the full unsold register. Base-price values are provided for 2027 only; 2018–2026 replay lots therefore use a clearly labelled StumpScore ₹20 lakh simulation base. For 2027, recorded base prices are used. 2027 performance statistics are not yet available in the dataset.

## Coverage boundaries

- 2008–2017: season rules, franchise eras, purse/currency presets and record-buy summaries are included. Complete player-by-player auction and bid histories are not yet bundled for these seasons. Their replays use the real Sportmonks player catalogue and are rule re-enactments, not exact historical player-pool replays.
- 2018–2027: sold-player bidding rows and season contract/performance records are included from the attributed dataset. Recorded retained/carried/drafted/traded contracts are preloaded into their franchises for the relevant season; sold-player auction lots are used for the replay. Official retention counts can exceed the bundled performance dataset's retained-player rows in some seasons (notably 2019–2024), because the dataset does not include every non-playing contracted player. StumpScore shows both counts and does not invent missing player records. The publisher's sold-only bidding limitation means the full unsold shortlist is not represented.
- Team purse balances for 2025–2027 are taken from official IPL/BCCI retention announcements. 2018–2024 franchise opening balances use the cited official retention releases or auction-day purse trackers; 2024 values reflect post-trade auction-day balances.
- Historical auction re-enactments are independent StumpScore simulations; they do not reproduce official IPL auction video, proprietary auctioneer software or every legal/administrative exception.
