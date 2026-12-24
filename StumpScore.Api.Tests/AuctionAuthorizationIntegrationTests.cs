using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

public sealed class AuctionAuthorizationIntegrationTests
{
    [Fact]
    public async Task RoomTokens_EnforceMembershipHostRoleAndParticipantIdentity()
    {
        using var factory = new StumpScoreTestFactory();
        using var client = factory.CreateClient();

        var createResponse = await client.PostAsJsonAsync("/api/auction/rooms", new
        {
            name = "Security test room",
            host = "Host Manager",
            mode = "multiplayer",
            teamCount = 4,
            purse = 12000,
            squadLimit = 25,
            overseasLimit = 8,
            bidTimerSeconds = 20,
            format = "mega",
            isPublic = false,
            autoFillBots = true
        });
        var createText = await createResponse.Content.ReadAsStringAsync();
        Assert.True(createResponse.StatusCode == HttpStatusCode.Created, $"Room creation failed ({(int)createResponse.StatusCode}): {createText}");
        using var created = JsonDocument.Parse(await createResponse.Content.ReadAsStringAsync());
        var state = created.RootElement.GetProperty("state");
        var code = state.GetProperty("code").GetString()!;
        var hostToken = created.RootElement.GetProperty("participant_token").GetString()!;
        var teamId = state.GetProperty("teams")[1].GetProperty("id").GetString()!;

        using (var unauthenticated = new HttpRequestMessage(HttpMethod.Post, $"/api/auction/rooms/{code}/start?host=Host%20Manager"))
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(unauthenticated)).StatusCode);

        var joinResponse = await client.PostAsJsonAsync($"/api/auction/rooms/{code}/join", new
        {
            participant = "Second Manager",
            team_id = teamId
        });
        var joinText = await joinResponse.Content.ReadAsStringAsync();
        Assert.True(joinResponse.StatusCode == HttpStatusCode.OK, $"Join failed ({(int)joinResponse.StatusCode}): {joinText}");
        using var joined = JsonDocument.Parse(joinText);
        var managerToken = joined.RootElement.GetProperty("participant_token").GetString()!;
        var managerStart = new HttpRequestMessage(HttpMethod.Post, $"/api/auction/rooms/{code}/start?host=Second%20Manager");
        managerStart.Headers.Add("X-Auction-Participant-Token", managerToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(managerStart)).StatusCode);

        var hostStart = new HttpRequestMessage(HttpMethod.Post, $"/api/auction/rooms/{code}/start?host=Host%20Manager");
        hostStart.Headers.Add("X-Auction-Participant-Token", hostToken);
        var startResponse = await client.SendAsync(hostStart);
        Assert.Equal(HttpStatusCode.OK, startResponse.StatusCode);
        using var started = JsonDocument.Parse(await startResponse.Content.ReadAsStringAsync());
        var basePrice = started.RootElement.GetProperty("players")[0].GetProperty("base_price").GetDecimal();

        var spoofedBid = new HttpRequestMessage(HttpMethod.Post, $"/api/auction/rooms/{code}/bid")
        {
            Content = JsonContent.Create(new { participant = "Host Manager", amount = basePrice })
        };
        spoofedBid.Headers.Add("X-Auction-Participant-Token", managerToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(spoofedBid)).StatusCode);

        var validBid = new HttpRequestMessage(HttpMethod.Post, $"/api/auction/rooms/{code}/bid")
        {
            Content = JsonContent.Create(new { participant = "Second Manager", amount = basePrice })
        };
        validBid.Headers.Add("X-Auction-Participant-Token", managerToken);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(validBid)).StatusCode);
    }

    [Fact]
    public async Task LocalMatchDeliveries_RequireTheCreatorScoringToken()
    {
        using var factory = new StumpScoreTestFactory();
        using var client = factory.CreateClient();
        var create = await client.PostAsJsonAsync("/api/matches", new
        {
            team_a = "Harbour XI",
            team_b = "Valley XI",
            venue = "Community Ground",
            overs = 20
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var created = JsonDocument.Parse(await create.Content.ReadAsStringAsync());
        var matchId = created.RootElement.GetProperty("match").GetProperty("id").GetString()!;
        var scoringToken = created.RootElement.GetProperty("scoring_token").GetString()!;

        var anonymousDelivery = await client.PostAsJsonAsync($"/api/matches/{matchId}/deliveries", new { runs = 4 });
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousDelivery.StatusCode);

        var invalidRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/matches/{matchId}/deliveries")
        {
            Content = JsonContent.Create(new { runs = 4 })
        };
        invalidRequest.Headers.Add("X-Scoring-Token", "not-a-valid-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(invalidRequest)).StatusCode);

        var validRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/matches/{matchId}/deliveries")
        {
            Content = JsonContent.Create(new { runs = 4 })
        };
        validRequest.Headers.Add("X-Scoring-Token", scoringToken);
        var validResponse = await client.SendAsync(validRequest);
        Assert.Equal(HttpStatusCode.OK, validResponse.StatusCode);
        using var score = JsonDocument.Parse(await validResponse.Content.ReadAsStringAsync());
        Assert.Equal(4, score.RootElement.GetProperty("score").GetProperty("runs").GetInt32());
    }
}

public sealed class StumpScoreTestFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection auctionConnection = new("Data Source=:memory:");
    private readonly SqliteConnection scoreConnection = new("Data Source=:memory:");
    private readonly string? previousSportmonksToken = Environment.GetEnvironmentVariable("SPORTMONKS_API_TOKEN");

    public StumpScoreTestFactory()
    {
        Environment.SetEnvironmentVariable("SPORTMONKS_API_TOKEN", "test-sportmonks-token");
        auctionConnection.Open();
        scoreConnection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AuctionDb>>();
            services.RemoveAll<AuctionDb>();
            services.AddDbContext<AuctionDb>(options => options.UseSqlite(auctionConnection));

            services.RemoveAll<DbContextOptions<StumpScoreDb>>();
            services.RemoveAll<StumpScoreDb>();
            services.AddDbContext<StumpScoreDb>(options => options.UseSqlite(scoreConnection));

            services.RemoveAll<IHttpClientFactory>();
            services.AddSingleton<IHttpClientFactory, TestSportmonksHttpClientFactory>();

            services.RemoveAll<Microsoft.Extensions.Hosting.IHostedService>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            auctionConnection.Dispose();
            scoreConnection.Dispose();
            Environment.SetEnvironmentVariable("SPORTMONKS_API_TOKEN", previousSportmonksToken);
        }
    }
}


public sealed class TestSportmonksHttpClientFactory : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(new TestSportmonksHandler()) { BaseAddress = new Uri("https://cricket.sportmonks.com/api/v2.0/") };
}

public sealed class TestSportmonksHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? "";
        string json;
        if (path.EndsWith("/players", StringComparison.OrdinalIgnoreCase))
        {
            var players = Enumerable.Range(1, 30).Select(index => new
            {
                id = index,
                country_id = index % 2 == 0 ? 2 : 1,
                fullname = $"Test Player {index}",
                battingstyle = index % 2 == 0 ? "left-hand-bat" : "right-hand-bat",
                bowlingstyle = index % 3 == 0 ? "legbreak" : "right-arm-fast",
                position = new { name = index % 5 == 0 ? "Wicketkeeper" : index % 4 == 0 ? "Allrounder" : index % 3 == 0 ? "Bowler" : "Batsman" },
                image_path = (string?)null
            });
            json = JsonSerializer.Serialize(new { data = players });
        }
        else if (path.EndsWith("/countries", StringComparison.OrdinalIgnoreCase))
        {
            json = JsonSerializer.Serialize(new { data = new[] { new { id = 1, name = "India" }, new { id = 2, name = "Australia" } } });
        }
        else
        {
            json = "{\"data\":[]}";
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json")
        });
    }
}
