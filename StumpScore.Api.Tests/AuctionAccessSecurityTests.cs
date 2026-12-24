using Xunit;

public sealed class AuctionAccessSecurityTests
{
    [Fact]
    public void CreateToken_ProducesUrlSafeHighEntropyValue()
    {
        var token = AuctionAccessSecurity.CreateToken();

        Assert.Equal(43, token.Length);
        Assert.DoesNotContain("+", token);
        Assert.DoesNotContain("/", token);
        Assert.DoesNotContain("=", token);
    }

    [Fact]
    public void Hash_IsDeterministicAndDoesNotReturnTheRawToken()
    {
        const string token = "test-participant-secret";

        var first = AuctionAccessSecurity.Hash(token);
        var second = AuctionAccessSecurity.Hash(token);

        Assert.Equal(first, second);
        Assert.NotEqual(token, first);
        Assert.Equal(64, first.Length);
        Assert.Matches("^[0-9A-F]{64}$", first);
    }

    [Fact]
    public void CreateToken_GeneratesDistinctValues()
    {
        var tokens = Enumerable.Range(0, 100)
            .Select(_ => AuctionAccessSecurity.CreateToken())
            .ToArray();

        Assert.Equal(tokens.Length, tokens.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Hash_SeparatesDifferentTokens()
    {
        Assert.NotEqual(
            AuctionAccessSecurity.Hash("manager-one"),
            AuctionAccessSecurity.Hash("manager-two"));
    }
}
