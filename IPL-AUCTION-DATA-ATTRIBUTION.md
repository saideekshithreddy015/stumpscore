# IPL Auction Historical Dataset Attribution

StumpScore includes adapted data from **iplt20players.com (2026), IPL auction dataset 2018–2027, version 1**.

- Dataset: https://iplt20players.com/data
- DOI: https://doi.org/10.5281/zenodo.25362035
- Licence: Creative Commons Attribution 4.0 International (CC BY 4.0): https://creativecommons.org/licenses/by/4.0/
- Original data sources listed by the publisher: IPLT20.com, Cricbuzz, Cricsheet and Wikidata.
- Cricsheet-derived ball-by-ball performance figures retain Cricsheet attribution under the Open Data Commons Attribution (ODC-BY) licence.

The dataset is adapted into StumpScore's historical auction archive. Season coverage is 2018–2027. It contains 621 player identities, 2,237 player-season contract/performance rows and 1,944 franchise bidding rows. The publisher notes that the bidding file covers sold players only; base-price fields are available for 2027 only; 2027 season performance is not yet available. Do not interpret missing values as zero or as a player being unsold.

StumpScore's auction simulation, UI and rules engine are original implementations and are not copied from the publisher's site.


## Historical auction summaries, 2008–2017

For 2008–2017, StumpScore now loads the player-by-player published sale ledger from Fine Leg XI's season auction pages at request time (six-hour server cache). Each sale record includes player, winning franchise, published base price where present, and published winning price. The site reports 686 sales across these ten seasons in its season tables; StumpScore displays the rows returned by the source and does not synthesize missing players. The source pages are:

- https://fineleg.app/almanack/auctions/2008
- https://fineleg.app/almanack/auctions/2009
- https://fineleg.app/almanack/auctions/2010
- https://fineleg.app/almanack/auctions/2011
- https://fineleg.app/almanack/auctions/2012
- https://fineleg.app/almanack/auctions/2013
- https://fineleg.app/almanack/auctions/2014
- https://fineleg.app/almanack/auctions/2015
- https://fineleg.app/almanack/auctions/2016
- https://fineleg.app/almanack/auctions/2017

Fine Leg XI identifies its historical sales and prices as sourced from Wikipedia's "List of Indian Premier League personnel changes" season pages, with later years cross-checked against IPL lists. Fine Leg XI is an independent, unofficial archive and is not affiliated with the BCCI, IPL or franchises. StumpScore links to those full sale-by-sale pages rather than claiming to own or reproduce their complete player-level dataset.

**Coverage and limits:** the 2008–2017 in-app historical archive renders every published sale row returned by the Fine Leg XI source. Fine Leg XI is an unofficial secondary archive whose methodology cites Wikipedia season pages; it is not a BCCI data feed. It does not provide a timestamped full bid transcript, and its pages explicitly exclude retentions and trades. Unsold shortlist records are not included in the sale table; StumpScore never infers an unsold result from absence. Accordingly, the 2008–2017 season simulator remains a rules-based re-enactment rather than a claim to reproduce the original auction event or every unsold lot.
