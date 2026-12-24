using Xunit;

public sealed class LocalInningsScoringTests
{
    [Fact]
    public void NormalDelivery_AddsRunsAndOneLegalBall()
    {
        var innings = new InningsState();
        innings.Apply(4, "none", false);

        Assert.Equal(4, innings.Runs);
        Assert.Equal(1, innings.LegalBalls);
        Assert.Equal("Batter 1", innings.Striker);
    }

    [Fact]
    public void OddRuns_RotateStrike()
    {
        var innings = new InningsState();
        innings.Apply(1, "none", false);

        Assert.Equal("Batter 2", innings.Striker);
        Assert.Equal("Batter 1", innings.NonStriker);
    }

    [Fact]
    public void Wide_AddsAnExtraAndDoesNotUseALegalBall()
    {
        var innings = new InningsState();
        innings.Apply(1, "wide", false);

        Assert.Equal(2, innings.Runs);
        Assert.Equal(0, innings.LegalBalls);
        Assert.Equal("Batter 2", innings.Striker);
    }

    [Fact]
    public void Bye_IsARealRunAndAlegalDelivery()
    {
        var innings = new InningsState();
        innings.Apply(1, "bye", false);

        Assert.Equal(1, innings.Runs);
        Assert.Equal(1, innings.LegalBalls);
        Assert.Equal("Batter 2", innings.Striker);
    }

    [Fact]
    public void OverLimit_CompletesTheInnings()
    {
        var innings = new InningsState { TotalOvers = 1 };
        for (var ball = 0; ball < 6; ball++) innings.Apply(0, "none", false);

        Assert.Equal(6, innings.LegalBalls);
        Assert.Equal("completed", innings.Status);
    }

    [Fact]
    public void UnsupportedExtra_IsRejected()
    {
        var innings = new InningsState();
        Assert.Throws<ArgumentException>(() => innings.Apply(0, "penalty", false));
    }
}
