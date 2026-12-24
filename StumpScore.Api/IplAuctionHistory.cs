public sealed record IplAuctionSeasonProfile(
    int Season, string AuctionType, string Currency, decimal PurseUnits, int TeamCount,
    int MinSquad, int MaxSquad, int OverseasSquadLimit, int RetentionLimit, int RtmLimit,
    string? AuctionDate, string? Venue, string? RecordBuy, string? RecordTeam,
    decimal? RecordPriceUnits, int? PlayersSold, decimal? TotalSpentUnits,
    string RulesNote, string DataCoverage)
{
    public Dictionary<string, decimal> TeamPurseUnits { get; init; } = new();
    public int? RetainedPlayersCount { get; init; }
    public int? RetainedOverseasPlayers { get; init; }
    public int? AvailableAuctionSlots { get; init; }
    public int? AvailableOverseasSlots { get; init; }
    public decimal? RetentionSpendUnits { get; init; }
    public decimal? CombinedRemainingPurseUnits { get; init; }
}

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
        2018 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 4700, ["Delhi Daredevils"] = 5790, ["Kolkata Knight Riders"] = 6450, ["Mumbai Indians"] = 4700, ["Kings XI Punjab"] = 7325, ["Royal Challengers Bangalore"] = 5025, ["Rajasthan Royals"] = 6800, ["Sunrisers Hyderabad"] = 5950 }, RetainedPlayersCount = 18 },
        2019 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 1190, ["Delhi Capitals"] = 4230, ["Kolkata Knight Riders"] = 2710, ["Mumbai Indians"] = 1540, ["Kings XI Punjab"] = 3760, ["Royal Challengers Bangalore"] = 2655, ["Rajasthan Royals"] = 2225, ["Sunrisers Hyderabad"] = 1905 }, RetainedPlayersCount = 103 },
        2020 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 2800, ["Delhi Capitals"] = 5360, ["Kolkata Knight Riders"] = 4250, ["Mumbai Indians"] = 2650, ["Kings XI Punjab"] = 5155, ["Royal Challengers Bangalore"] = 3060, ["Rajasthan Royals"] = 3790, ["Sunrisers Hyderabad"] = 2495 }, RetainedPlayersCount = 89 },
        2021 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 2880, ["Delhi Capitals"] = 3955, ["Kolkata Knight Riders"] = 2375, ["Mumbai Indians"] = 2400, ["Punjab Kings"] = 5490, ["Royal Challengers Bangalore"] = 3780, ["Rajasthan Royals"] = 5105, ["Sunrisers Hyderabad"] = 2290 }, RetainedPlayersCount = 98 },
        2022 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 4800, ["Delhi Capitals"] = 5100, ["Gujarat Titans"] = 5200, ["Kolkata Knight Riders"] = 5600, ["Lucknow Super Giants"] = 5980, ["Mumbai Indians"] = 4800, ["Punjab Kings"] = 7400, ["Royal Challengers Bangalore"] = 5700, ["Rajasthan Royals"] = 6200, ["Sunrisers Hyderabad"] = 6800 }, RetainedPlayersCount = 27, RetainedOverseasPlayers = 8 },
        2023 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 2245, ["Delhi Capitals"] = 4095, ["Gujarat Titans"] = 2485, ["Kolkata Knight Riders"] = 4875, ["Lucknow Super Giants"] = 2435, ["Mumbai Indians"] = 3610, ["Punjab Kings"] = 4115, ["Royal Challengers Bangalore"] = 1050, ["Rajasthan Royals"] = 2350, ["Sunrisers Hyderabad"] = 4225 }, RetainedPlayersCount = 130 },
        2024 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 3550, ["Delhi Capitals"] = 3335, ["Gujarat Titans"] = 3815, ["Kolkata Knight Riders"] = 4420, ["Lucknow Super Giants"] = 2790, ["Mumbai Indians"] = 3440, ["Punjab Kings"] = 2930, ["Royal Challengers Bengaluru"] = 4385, ["Rajasthan Royals"] = 2930, ["Sunrisers Hyderabad"] = 3715 }, RetainedPlayersCount = 139 },
        2025 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 5500, ["Delhi Capitals"] = 7300, ["Gujarat Titans"] = 6900, ["Kolkata Knight Riders"] = 5100, ["Lucknow Super Giants"] = 6900, ["Mumbai Indians"] = 4500, ["Punjab Kings"] = 11050, ["Royal Challengers Bengaluru"] = 8300, ["Rajasthan Royals"] = 4100, ["Sunrisers Hyderabad"] = 4500 }, RetainedPlayersCount = 46, RetainedOverseasPlayers = 10, AvailableAuctionSlots = 204, AvailableOverseasSlots = 70, RetentionSpendUnits = 55850, CombinedRemainingPurseUnits = 64150 },
        2026 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 4340, ["Delhi Capitals"] = 2180, ["Gujarat Titans"] = 1290, ["Kolkata Knight Riders"] = 6430, ["Lucknow Super Giants"] = 2295, ["Mumbai Indians"] = 275, ["Punjab Kings"] = 1150, ["Royal Challengers Bengaluru"] = 1640, ["Rajasthan Royals"] = 1605, ["Sunrisers Hyderabad"] = 2550 }, RetainedPlayersCount = 173, RetainedOverseasPlayers = 49, AvailableAuctionSlots = 77, AvailableOverseasSlots = 31, RetentionSpendUnits = 101245, CombinedRemainingPurseUnits = 23755 },
        2027 => profile with { TeamPurseUnits = new Dictionary<string, decimal> { ["Chennai Super Kings"] = 2805, ["Delhi Capitals"] = 3950, ["Gujarat Titans"] = 875, ["Kolkata Knight Riders"] = 4165, ["Lucknow Super Giants"] = 4745, ["Mumbai Indians"] = 3260, ["Punjab Kings"] = 1860, ["Royal Challengers Bengaluru"] = 1415, ["Rajasthan Royals"] = 2705, ["Sunrisers Hyderabad"] = 4015 }, RetainedPlayersCount = 184, RetainedOverseasPlayers = 55, AvailableAuctionSlots = 66, AvailableOverseasSlots = 25, RetentionSpendUnits = 100205, CombinedRemainingPurseUnits = 29795 },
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
        if (year <= 2017) return ["Delhi Daredevils", "Gujarat Lions", "Kolkata Knight Riders", "Kings XI Punjab", "Mumbai Indians", "Rising Pune Supergiant", "Royal Challengers Bangalore", "Sunrisers Hyderabad"];
        if (year <= 2021) return ["Chennai Super Kings", year == 2018 ? "Delhi Daredevils" : "Delhi Capitals", year == 2021 ? "Punjab Kings" : "Kings XI Punjab", "Kolkata Knight Riders", "Mumbai Indians", "Rajasthan Royals", "Royal Challengers Bangalore", "Sunrisers Hyderabad"];
        return ["Chennai Super Kings", "Delhi Capitals", "Gujarat Titans", "Kolkata Knight Riders", "Lucknow Super Giants", "Mumbai Indians", "Punjab Kings", "Rajasthan Royals", year >= 2024 ? "Royal Challengers Bengaluru" : "Royal Challengers Bangalore", "Sunrisers Hyderabad"];
    }
    public static IplAuctionSeasonProfile? Get(int season) => All.FirstOrDefault(x => x.Season == season);
    public static decimal ToInternal(decimal amount, string currency) => currency == "USD" ? amount * 1000m : amount * 100m;
    public static decimal ToDisplay(decimal units, string currency) => currency == "USD" ? units / 1000m : units / 100m;
    public static string DisplayUnit(string currency) => currency == "USD" ? "USD million" : "₹ crore";
}
