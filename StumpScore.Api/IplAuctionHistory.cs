public sealed record IplAuctionSeasonProfile(
    int Season, string AuctionType, string Currency, decimal PurseUnits, int TeamCount,
    int MinSquad, int MaxSquad, int OverseasSquadLimit, int RetentionLimit, int RtmLimit,
    string? AuctionDate, string? Venue, string? RecordBuy, string? RecordTeam,
    decimal? RecordPriceUnits, int? PlayersSold, decimal? TotalSpentUnits,
    string RulesNote, string DataCoverage)
{
    public Dictionary<string, decimal> TeamPurseUnits { get; init; } = new();
    public Dictionary<string, int> TeamRtmRemaining { get; init; } = new();
    public int OverseasPlayingXILimit { get; init; } = 4;
    public int? RetainedPlayersCount { get; init; }
    public int? RetainedOverseasPlayers { get; init; }
    public int? AvailableAuctionSlots { get; init; }
    public int? AvailableOverseasSlots { get; init; }
    public decimal? RetentionSpendUnits { get; init; }
    public decimal? CombinedRemainingPurseUnits { get; init; }
    public int? OfficialShortlistCount { get; init; }
    public int? OfficialShortlistIndianCount { get; init; }
    public int? OfficialShortlistOverseasCount { get; init; }
    public int? OfficialShortlistAssociateCount { get; init; }
    public Dictionary<string, int> ReservePriceBands { get; init; } = new();
    public string? OfficialAuctionListUrl { get; init; }
    public string? HistoricalArchiveUrl { get; init; }
    public List<IplAuctionTeamSpend> TeamSpending { get; init; } = [];
    public bool AuctionPoolReady { get; init; }
    public string PoolStatus { get; init; } = "awaiting_verified_season_snapshot";
    public string PoolNote { get; init; } = "A complete auction entrant list and pre-auction franchise roster are required. No cross-season or sold-only fallback is allowed.";
}

public sealed record IplAuctionTeamSpend(string Team, int PlayersBought, decimal SpentUnits, string TopBuy, decimal TopBuyPriceUnits);

public static class IplAuctionHistory
{
    // Money units: INR = lakh; USD = thousand. This keeps historical auction currencies intact.
    private static readonly IplAuctionSeasonProfile[] Profiles =
    [
        new(2008,"initial","USD",5000,8,16,25,8,0,0,"20 Feb 2008","Mumbai","MS Dhoni","CSK",1500,null,null,"Initial franchise auction. Player categories A–H; 4 overseas players maximum in the playing XI. Original auction contract/retention details varied by franchise.","Top-buy and season-level archive; full official bid-by-bid feed not available in this archive."),
        new(2009,"mini","USD",2000,8,16,25,10,0,0,"6 Feb 2009","Goa","Andrew Flintoff / Kevin Pietersen","CSK / RCB",1550,17,null,"Mini auction for new players; uncapped Indian signings could also be made by direct agreement; maximum 4 overseas players in the XI.","Top-buy and season-level archive; full official bid-by-bid feed not available in this archive."),
        new(2010,"mini","USD",7000,8,16,25,10,0,0,"19 Jan 2010","Mumbai","Shane Bond / Kieron Pollard","KKR / MI",750,11,null,"Mini auction; franchise purse increased to USD 7 million. Maximum 4 overseas players in the XI.","Top-buy and season-level archive; full official bid-by-bid feed not available in this archive."),
        new(2011,"mega","USD",9000,10,16,30,10,4,0,"8–9 Jan 2011","Bengaluru","Gautam Gambhir","KKR",2400,127,62800,"Mega auction after franchises could retain up to four players; new Kochi and Pune franchises joined; maximum 4 overseas players in the XI.","Top-buy and season-level archive; official BCCI summary available; full player-level data not yet integrated."),
        new(2012,"mini","USD",2000,9,16,33,11,0,0,"4 Feb 2012","Bengaluru","Ravindra Jadeja","CSK",2000,25,null,"Mini auction with existing contracts carried forward; nine franchises; maximum 4 overseas players in the XI.","Top-buy and season-level archive; full official bid-by-bid feed not available in this archive."),
        new(2013,"mini","USD",12500,9,16,33,11,0,0,"3 Feb 2013","Chennai","Glenn Maxwell","MI",1000,37,11890,"Mini auction; franchise squad salary cap up to USD 12.5 million and squad size up to 33, with up to 11 overseas players; maximum 4 overseas players in the XI.","Top-buy and season-level archive; BCCI reported 37 buys for USD 11.89 million."),
        new(2014,"mega","INR",6000,8,16,27,9,5,3,"12–13 Feb 2014","Bengaluru","Yuvraj Singh","RCB",1400,154,26600,"Mega auction; salary cap ₹60 crore; up to five pre-auction retentions and RTM rights based on number retained; squad 16–27 with up to 9 overseas players; maximum 4 overseas in XI.","Top-buy and season-level archive; historical official player-list data available separately."),
        new(2015,"mini","INR",6300,8,16,27,9,0,0,"16 Feb 2015","Bengaluru","Yuvraj Singh","DD",1600,67,8730,"Mini auction under the ₹63 crore salary cap; squad rules carried forward from the 2014–16 cycle.","Top-buy and season-level archive; BCCI annual report records 67 sold players."),
        new(2016,"mini","INR",6615,8,16,27,9,0,0,"6 Feb 2016","Bengaluru","Shane Watson","RCB",950,94,14000,"Mini auction; ₹66.15 crore salary cap based on the 5% annual increase from the 2014 cap; squads carried forward.","Top-buy and season-level archive; historical full bid feed not available here."),
        new(2017,"mini","INR",6600,8,16,27,9,0,0,"20 Feb 2017","Bengaluru","Ben Stokes","RPS",1450,66,9115,"Mini auction; up to 27 squad players including up to 9 overseas; 2017 auction-day aggregate balance purse reported at ₹143.33 crore.","Top-buy and season-level archive; official IPL release provides team purse/squad balances."),
        new(2018,"mega","INR",8000,8,18,25,8,5,3,"27–28 Jan 2018","Bengaluru","Ben Stokes","RR",1250,169,43170,"Mega auction; up to five combined retention/RTM, with capped/uncapped composition limits; ₹80 crore salary cap; minimum spend 75%.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file. Unsold bid rows are not included."),
        new(2019,"mini","INR",8200,8,18,25,8,0,0,"18 Dec 2018","Jaipur","Jaydev Unadkat / Varun Chakravarthy","RR / KXIP",840,60,10680,"Mini auction; ₹82 crore salary cap; retained squads carried forward.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2020,"mini","INR",8500,8,18,25,8,0,0,"19 Dec 2019","Kolkata","Pat Cummins","KKR",1550,62,14030,"Mini auction; ₹85 crore salary cap; retained squads carried forward.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2021,"mini","INR",8500,8,18,25,8,0,0,"18 Feb 2021","Chennai","Chris Morris","RR",1625,57,14530,"Mini auction; ₹85 crore purse; eight franchises; squad cap 25 and up to 8 overseas players.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2022,"mega","INR",9000,10,18,25,8,4,0,"12–13 Feb 2022","Bengaluru","Ishan Kishan","MI",1525,204,55170,"Mega auction; ₹90 crore purse; up to four retentions with max 3 Indians, 2 overseas and 2 uncapped Indians; two new franchises; no RTM.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2023,"mini","INR",9500,10,18,25,8,0,0,"23 Dec 2022","Kochi","Sam Curran","PBKS",1850,80,16790,"Mini auction; ₹95 crore purse; ten franchises; squad cap 25 and up to 8 overseas players.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2024,"mini","INR",10000,10,18,25,8,0,0,"19 Dec 2023","Dubai","Mitchell Starc","KKR",2475,72,23045,"Mini auction; ₹100 crore purse; ten franchises; squad cap 25 and up to 8 overseas players.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2025,"mega","INR",12000,10,18,25,8,6,6,"24–25 Nov 2024","Jeddah","Rishabh Pant","LSG",2700,182,63915,"Mega auction; ₹120 crore purse; up to six combined retention/RTM, max 5 capped and 2 uncapped; match fee ₹7.5 lakh per playing member.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2026,"mini","INR",12500,10,18,25,8,0,0,"16 Dec 2025","Abu Dhabi","Cameron Green","KKR",2520,77,21545,"Mini auction; ₹125 crore auction purse; 2025–27 salary-cap cycle; match fee and player regulations continue.","Full sold-player and franchise bidding dataset for 2018–2027; see attribution file."),
        new(2027,"mini","INR",13000,10,18,25,8,0,0,"16 Dec 2026","Goa","Matheesha Pathirana","MI",2800,68,22325,"Mini auction; ₹130 crore auction purse; 2025–27 regulations; up to 25 squad players and 8 overseas players; match fee ₹7.5 lakh per playing member.","Full sold-player and franchise bidding dataset for 2018–2027; 2027 season performance is not yet available.")
    ];

    public static IReadOnlyList<IplAuctionSeasonProfile> All => Profiles.Select(Enrich).ToArray();
    private static IplAuctionSeasonProfile Enrich(IplAuctionSeasonProfile profile) => profile.Season switch
    {
        2008 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2008", TeamSpending = [
            new("Deccan Chargers",11,5880,"Andrew Symonds",1350), new("Chennai Super Kings",11,5830,"MS Dhoni",1500),
            new("Kolkata Knight Riders",12,5150,"Ishant Sharma",950), new("Kings XI Punjab",12,5120,"Irfan Pathan",925),
            new("Delhi Daredevils",11,4880,"Gautam Gambhir",725), new("Royal Challengers Bangalore",12,4080,"Jacques Kallis",900),
            new("Mumbai Indians",8,4030,"Sanath Jayasuriya",975), new("Rajasthan Royals",12,3080,"Mohammad Kaif",675)] },
        2009 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2009", TeamSpending = [
            new("Chennai Super Kings",3,1740,"Andrew Flintoff",1550), new("Royal Challengers Bangalore",2,1710,"Kevin Pietersen",1550),
            new("Mumbai Indians",3,1180,"JP Duminy",950), new("Rajasthan Royals",2,1020,"Tyron Henderson",650),
            new("Kolkata Knight Riders",1,600,"Mashrafe Mortaza",600), new("Kings XI Punjab",2,600,"Ravi Bopara",450),
            new("Delhi Daredevils",2,550,"Owais Shah",275), new("Deccan Chargers",2,250,"Fidel Edwards",150)] },
        2010 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2010", TeamSpending = [
            new("Mumbai Indians",1,750,"Kieron Pollard",750), new("Kolkata Knight Riders",1,750,"Shane Bond",750),
            new("Deccan Chargers",1,720,"Kemar Roach",720), new("Delhi Daredevils",1,610,"Wayne Parnell",610),
            new("Kings XI Punjab",2,300,"Mohammad Kaif",250), new("Royal Challengers Bangalore",1,220,"Eoin Morgan",220),
            new("Rajasthan Royals",2,150,"Damien Martyn",100), new("Chennai Super Kings",2,150,"Justin Kemp",100)] },
        2011 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2011", TeamSpending = [
            new("Kolkata Knight Riders",12,8570,"Gautam Gambhir",2400), new("Pune Warriors",15,8270,"Robin Uthappa",2100),
            new("Kochi Tuskers Kerala",16,7590,"Mahela Jayawardene",1500), new("Kings XI Punjab",11,6950,"David Hussey",1400),
            new("Deccan Chargers",14,6880,"Dale Steyn",1200), new("Royal Challengers Bangalore",15,6840,"Saurabh Tiwary",1600),
            new("Delhi Daredevils",16,6450,"Irfan Pathan",1900), new("Chennai Super Kings",14,4120,"Ravichandran Ashwin",850),
            new("Mumbai Indians",8,4020,"Rohit Sharma",2000), new("Rajasthan Royals",6,3100,"Ross Taylor",1000)] },
        2012 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2012", TeamSpending = [
            new("Chennai Super Kings",1,2000,"Ravindra Jadeja",2000), new("Delhi Daredevils",3,1900,"Mahela Jayawardene",1400),
            new("Mumbai Indians",5,1700,"Thisara Perera",650), new("Kolkata Knight Riders",3,1650,"Brendon McCullum",900),
            new("Royal Challengers Bangalore",2,1220,"Vinay Kumar",1000), new("Rajasthan Royals",5,1160,"Brad Hodge",475),
            new("Deccan Chargers",3,820,"Parthiv Patel",650), new("Kings XI Punjab",3,550,"Azhar Mahmood",200)] },
        2013 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2013", TeamSpending = [
            new("Pune Warriors",4,2500,"Ajantha Mendis",725), new("Mumbai Indians",5,2000,"Glenn Maxwell",1000),
            new("Royal Challengers Bangalore",7,1810,"Jaydev Unadkat",525), new("Sunrisers Hyderabad",6,1420,"Thisara Perera",675),
            new("Chennai Super Kings",5,1280,"Chris Morris",625), new("Kings XI Punjab",2,800,"Manpreet Gony",500),
            new("Delhi Daredevils",3,760,"Johan Botha",450), new("Kolkata Knight Riders",2,675,"Sachithra Senanayake",625),
            new("Rajasthan Royals",3,630,"James Faulkner",400)] },
        2014 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2014", TeamSpending = [
            new("Delhi Daredevils",23,6000,"Dinesh Karthik",1250), new("Kings XI Punjab",21,3940,"Mitchell Johnson",650),
            new("Sunrisers Hyderabad",22,3865,"David Warner",550), new("Kolkata Knight Riders",19,3700,"Jacques Kallis",550),
            new("Royal Challengers Bangalore",18,3185,"Yuvraj Singh",1400), new("Mumbai Indians",16,2095,"Michael Hussey",500),
            new("Chennai Super Kings",15,2080,"Faf du Plessis",475), new("Rajasthan Royals",20,1695,"Steve Smith",400)] },
        2015 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2015", TeamSpending = [
            new("Delhi Daredevils",13,3810,"Yuvraj Singh",1600), new("Royal Challengers Bangalore",9,1880,"Dinesh Karthik",1050),
            new("Sunrisers Hyderabad",10,1170,"Trent Boult",380), new("Mumbai Indians",10,510,"Aaron Finch",320),
            new("Chennai Super Kings",8,410,"Irfan Pathan",150), new("Kolkata Knight Riders",7,400,"KC Cariappa",240),
            new("Kings XI Punjab",3,340,"Murali Vijay",300), new("Rajasthan Royals",6,210,"Chris Morris",140)] },
        2016 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2016", TeamSpending = [
            new("Delhi Daredevils",14,3100,"Pawan Negi",850), new("Sunrisers Hyderabad",10,2175,"Yuvraj Singh",700),
            new("Rising Pune Supergiants",18,2130,"Mitchell Marsh",480), new("Gujarat Lions",19,2085,"Paras Dogra",400),
            new("Royal Challengers Bangalore",11,1545,"Shane Watson",950), new("Mumbai Indians",7,1310,"Jos Buttler",380),
            new("Kings XI Punjab",8,1055,"Mohit Sharma",650), new("Kolkata Knight Riders",7,570,"Jaydev Unadkat",160)] },
        2017 => profile with { HistoricalArchiveUrl = "https://fineleg.app/almanack/auctions/2017", TeamSpending = [
            new("Rising Pune Supergiant",9,1720,"Ben Stokes",1450), new("Royal Challengers Bangalore",5,1540,"Tymal Mills",1200),
            new("Kolkata Knight Riders",9,1435,"Trent Boult",500), new("Delhi Daredevils",9,1405,"Kagiso Rabada",500),
            new("Kings XI Punjab",8,945,"T Natarajan",300), new("Sunrisers Hyderabad",8,865,"Rashid Khan",400),
            new("Mumbai Indians",7,820,"Karn Sharma",320), new("Gujarat Lions",11,385,"Jason Roy",100)] },
        2018 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 4700, ["Delhi Daredevils"] = 4700, ["Kolkata Knight Riders"] = 5900, ["Mumbai Indians"] = 4700, ["Kings XI Punjab"] = 6750, ["Royal Challengers Bangalore"] = 4900, ["Rajasthan Royals"] = 6750, ["Sunrisers Hyderabad"] = 5900 }, RetainedPlayersCount = 18, TeamRtmRemaining = new Dictionary<string, int> { ["Chennai Super Kings"] = 2, ["Delhi Daredevils"] = 2, ["Kolkata Knight Riders"] = 3, ["Mumbai Indians"] = 2, ["Kings XI Punjab"] = 3, ["Royal Challengers Bangalore"] = 2, ["Rajasthan Royals"] = 3, ["Sunrisers Hyderabad"] = 3 } },
        2019 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 840, ["Delhi Capitals"] = 2550, ["Kolkata Knight Riders"] = 1520, ["Mumbai Indians"] = 1115, ["Kings XI Punjab"] = 3620, ["Royal Challengers Bangalore"] = 1815, ["Rajasthan Royals"] = 2095, ["Sunrisers Hyderabad"] = 970 }, RetainedPlayersCount = 130, RetainedOverseasPlayers = 44, AvailableAuctionSlots = 70, AvailableOverseasSlots = 20 },
        2020 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 1460, ["Delhi Capitals"] = 2785, ["Kolkata Knight Riders"] = 3565, ["Mumbai Indians"] = 1305, ["Kings XI Punjab"] = 4270, ["Royal Challengers Bangalore"] = 2790, ["Rajasthan Royals"] = 2890, ["Sunrisers Hyderabad"] = 1700 }, RetainedPlayersCount = 127, RetainedOverseasPlayers = 35, AvailableAuctionSlots = 73, AvailableOverseasSlots = 29 },
        2021 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 2290, ["Delhi Capitals"] = 1290.18m, ["Kolkata Knight Riders"] = 1075, ["Mumbai Indians"] = 1535, ["Punjab Kings"] = 5320, ["Royal Challengers Bangalore"] = 3590, ["Rajasthan Royals"] = 3485, ["Sunrisers Hyderabad"] = 1075 }, RetainedPlayersCount = 139, RetainedOverseasPlayers = 42, AvailableAuctionSlots = 61, AvailableOverseasSlots = 22 },
        2022 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 4800, ["Delhi Capitals"] = 4750, ["Gujarat Titans"] = 5200, ["Kolkata Knight Riders"] = 4800, ["Lucknow Super Giants"] = 5900, ["Mumbai Indians"] = 4800, ["Punjab Kings"] = 7200, ["Royal Challengers Bangalore"] = 5700, ["Rajasthan Royals"] = 6200, ["Sunrisers Hyderabad"] = 6800 }, RetainedPlayersCount = 27, RetainedOverseasPlayers = 8, AvailableAuctionSlots = 217, AvailableOverseasSlots = 70 },
        2023 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 2045, ["Delhi Capitals"] = 1945, ["Gujarat Titans"] = 1925, ["Kolkata Knight Riders"] = 705, ["Lucknow Super Giants"] = 2335, ["Mumbai Indians"] = 2055, ["Punjab Kings"] = 3220, ["Royal Challengers Bangalore"] = 875, ["Rajasthan Royals"] = 1320, ["Sunrisers Hyderabad"] = 4225 }, RetainedPlayersCount = 163, RetainedOverseasPlayers = 50, AvailableAuctionSlots = 87, AvailableOverseasSlots = 30 },
        2024 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 3140, ["Delhi Capitals"] = 2895, ["Gujarat Titans"] = 3815, ["Kolkata Knight Riders"] = 3270, ["Lucknow Super Giants"] = 1315, ["Mumbai Indians"] = 1775, ["Punjab Kings"] = 2910, ["Royal Challengers Bengaluru"] = 2325, ["Rajasthan Royals"] = 1450, ["Sunrisers Hyderabad"] = 3400 }, RetainedPlayersCount = 173, RetainedOverseasPlayers = 50, AvailableAuctionSlots = 77, AvailableOverseasSlots = 30 },
        2025 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 5500, ["Delhi Capitals"] = 7300, ["Gujarat Titans"] = 6900, ["Kolkata Knight Riders"] = 5100, ["Lucknow Super Giants"] = 6900, ["Mumbai Indians"] = 4500, ["Punjab Kings"] = 11050, ["Royal Challengers Bengaluru"] = 8300, ["Rajasthan Royals"] = 4100, ["Sunrisers Hyderabad"] = 4500 }, RetainedPlayersCount = 46, RetainedOverseasPlayers = 10, AvailableAuctionSlots = 204, AvailableOverseasSlots = 70, RetentionSpendUnits = 55850, CombinedRemainingPurseUnits = 64150, TeamRtmRemaining = new Dictionary<string, int> { ["Chennai Super Kings"] = 1, ["Delhi Capitals"] = 2, ["Gujarat Titans"] = 1, ["Kolkata Knight Riders"] = 0, ["Lucknow Super Giants"] = 1, ["Mumbai Indians"] = 1, ["Punjab Kings"] = 4, ["Royal Challengers Bengaluru"] = 3, ["Rajasthan Royals"] = 0, ["Sunrisers Hyderabad"] = 1 } },
        2026 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 4340, ["Delhi Capitals"] = 2180, ["Gujarat Titans"] = 1290, ["Kolkata Knight Riders"] = 6430, ["Lucknow Super Giants"] = 2295, ["Mumbai Indians"] = 275, ["Punjab Kings"] = 1150, ["Royal Challengers Bengaluru"] = 1640, ["Rajasthan Royals"] = 1605, ["Sunrisers Hyderabad"] = 2550 }, RetainedPlayersCount = 173, RetainedOverseasPlayers = 49, AvailableAuctionSlots = 77, AvailableOverseasSlots = 31, RetentionSpendUnits = 101245, CombinedRemainingPurseUnits = 23755 },
        2027 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 2805, ["Delhi Capitals"] = 3950, ["Gujarat Titans"] = 875, ["Kolkata Knight Riders"] = 4165, ["Lucknow Super Giants"] = 4745, ["Mumbai Indians"] = 3260, ["Punjab Kings"] = 1860, ["Royal Challengers Bengaluru"] = 1415, ["Rajasthan Royals"] = 2705, ["Sunrisers Hyderabad"] = 4015 }, RetainedPlayersCount = 184, RetainedOverseasPlayers = 55, AvailableAuctionSlots = 66, AvailableOverseasSlots = 25, RetentionSpendUnits = 100205, CombinedRemainingPurseUnits = 29795, OfficialShortlistCount = 282, OfficialShortlistIndianCount = 208, OfficialShortlistOverseasCount = 74, OfficialShortlistAssociateCount = 2, ReservePriceBands = new Dictionary<string, int> { ["200"] = 25, ["150"] = 7, ["125"] = 2, ["100"] = 16, ["75"] = 26, ["50"] = 6, ["40"] = 4, ["30"] = 196 }, OfficialAuctionListUrl = "https://www.iplt20.com/cms/files/jot2qw8s50z1/1C2rzkzPKzoAooxX6DUxJ2/b633d1609992f6d5e4b1ba340ecf1be2/TATA_IPL_2027_Auction_List_16th_December.pdf" },
        _ => profile
    };
    public static IReadOnlyList<string> TeamNames(int? season)
    {
        if (season is null) return ["Mumbai Mariners", "Chennai Kings", "Bengaluru Blazers", "Kolkata Knights", "Hyderabad Hawks", "Delhi Dynamos", "Rajasthan Royals", "Punjab Panthers", "Lucknow Lions", "Ahmedabad Titans"];
        var year = season.Value;
        if (year <= 2010) return ["Chennai Super Kings", "Delhi Daredevils", "Kings XI Punjab", "Kolkata Knight Riders", "Mumbai Indians", "Rajasthan Royals", "Royal Challengers Bangalore", "Deccan Chargers"];
        if (year == 2011) return ["Chennai Super Kings", "Delhi Daredevils", "Kings XI Punjab", "Kolkata Knight Riders", "Mumbai Indians", "Rajasthan Royals", "Royal Challengers Bangalore", "Deccan Chargers", "Kochi Tuskers Kerala", "Pune Warriors India"];
        if (year == 2012) return ["Chennai Super Kings", "Delhi Daredevils", "Kings XI Punjab", "Kolkata Knight Riders", "Mumbai Indians", "Rajasthan Royals", "Royal Challengers Bangalore", "Deccan Chargers", "Pune Warriors India"];
        if (year == 2013) return ["Chennai Super Kings", "Delhi Daredevils", "Kings XI Punjab", "Kolkata Knight Riders", "Mumbai Indians", "Rajasthan Royals", "Royal Challengers Bangalore", "Sunrisers Hyderabad", "Pune Warriors India"];
        if (year <= 2015) return ["Chennai Super Kings", "Delhi Daredevils", "Kings XI Punjab", "Kolkata Knight Riders", "Mumbai Indians", "Rajasthan Royals", "Royal Challengers Bangalore", "Sunrisers Hyderabad"];
        if (year <= 2017) return ["Delhi Daredevils", "Gujarat Lions", "Kolkata Knight Riders", "Kings XI Punjab", "Mumbai Indians", year == 2016 ? "Rising Pune Supergiants" : "Rising Pune Supergiant", "Royal Challengers Bangalore", "Sunrisers Hyderabad"];
        if (year <= 2021) return ["Chennai Super Kings", year == 2018 ? "Delhi Daredevils" : "Delhi Capitals", year == 2021 ? "Punjab Kings" : "Kings XI Punjab", "Kolkata Knight Riders", "Mumbai Indians", "Rajasthan Royals", "Royal Challengers Bangalore", "Sunrisers Hyderabad"];
        return ["Chennai Super Kings", "Delhi Capitals", "Gujarat Titans", "Kolkata Knight Riders", "Lucknow Super Giants", "Mumbai Indians", "Punjab Kings", "Rajasthan Royals", year >= 2024 ? "Royal Challengers Bengaluru" : "Royal Challengers Bangalore", "Sunrisers Hyderabad"];
    }
    public static IplAuctionSeasonProfile? Get(int season) => All.FirstOrDefault(x => x.Season == season);
    public static decimal ToInternal(decimal amount, string currency) => currency == "USD" ? amount * 1000m : amount * 100m;
    public static decimal ToDisplay(decimal units, string currency) => currency == "USD" ? units / 1000m : units / 100m;
    public static string DisplayUnit(string currency) => currency == "USD" ? "USD million" : "₹ crore";
}
