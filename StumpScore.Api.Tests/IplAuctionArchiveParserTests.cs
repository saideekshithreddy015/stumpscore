using Xunit;

public sealed class IplAuctionArchiveParserTests
{
    [Fact]
    public void ParsesUsdSaleRowsAndConvertsToThousandDollarUnits()
    {
        const string html = """
            <html><body><table>
              <tr><th>Player</th><th>Bought by</th><th>Base</th><th>Price</th><th>Card</th></tr>
              <tr><td><a>MS Dhoni</a></td><td><a>Chennai Super Kings</a></td><td>$400,000</td><td>$1.5m</td><td>85</td></tr>
            </table></body></html>
            """;
        var rows = IplAuctionArchiveModule.ParseSales(html, 2008, "https://fineleg.app/almanack/auctions/2008");
        var sale = Assert.Single(rows);
        Assert.Equal("MS Dhoni", sale.Player);
        Assert.Equal("Chennai Super Kings", sale.Franchise);
        Assert.Equal(400m, sale.BaseUnits);
        Assert.Equal(1500m, sale.SoldUnits);
    }

    [Fact]
    public void ParsesRupeeCroreAndLakhPricesIntoLakhUnits()
    {
        const string html = """
            <table>
              <tr><th>Player</th><th>Bought by</th><th>Base</th><th>Price</th></tr>
              <tr><td>Ben Stokes</td><td>Rising Pune Supergiant</td><td>₹2 cr</td><td>₹14.5 cr</td></tr>
              <tr><td>Jaydev Unadkat</td><td>Rising Pune Supergiant</td><td>₹30 lakh</td><td>₹30 lakh</td></tr>
            </table>
            """;
        var rows = IplAuctionArchiveModule.ParseSales(html, 2017, "https://fineleg.app/almanack/auctions/2017");
        Assert.Equal(2, rows.Count);
        Assert.Equal(200m, rows[0].BaseUnits);
        Assert.Equal(1450m, rows[0].SoldUnits);
        Assert.Equal(30m, rows[1].BaseUnits);
        Assert.Equal(30m, rows[1].SoldUnits);
    }
}
