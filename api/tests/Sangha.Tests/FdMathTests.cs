using Sangha.Core.Deposits;

namespace Sangha.Tests;

/// <summary>The interest rules on the scheme sheet, checked with figures worked by hand.</summary>
public sealed class FdMathTests
{
    private static DateOnly D(string s) => DateOnly.Parse(s);

    [Fact]
    public void Short_deposits_earn_simple_interest() =>
        Assert.Equal(369.86m, FdMath.CumulativeInterest(10_000m, 7.5m, D("2026-10-30"), D("2027-04-28"))); // 180 days

    [Fact]
    public void One_year_compounds_four_times() =>
        // 1,00,000 × (1.02)^4 − 1,00,000 = 8,243.216
        Assert.Equal(8243.22m, FdMath.CumulativeInterest(100_000m, 8m, D("2027-01-01"), D("2028-01-01")));

    [Fact]
    public void Days_after_the_last_full_quarter_earn_simple_interest_on_the_grown_amount()
    {
        // 555 days from 30-10-2026: six quarters to 30-04-2028, then 7 days
        var grown = 100_000m * (decimal)Math.Pow(1 + 0.085 / 4, 6);
        var expected = Math.Round(grown + grown * 0.085m * 7 / 365 - 100_000m, 2, MidpointRounding.AwayFromZero);
        Assert.Equal(D("2028-05-07"), D("2026-10-30").AddDays(555));
        Assert.Equal(expected, FdMath.CumulativeInterest(100_000m, 8.5m, D("2026-10-30"), D("2028-05-07")), 1);
    }

    [Fact]
    public void Monthly_income_pays_the_same_every_month_and_a_broken_last_period()
    {
        var s = FdMath.PayoutSchedule(100_000m, 7.75m, "MONTHLY", D("2026-10-30"), D("2028-11-14"));
        Assert.Equal(25, s.Count);
        Assert.All(s.Take(24), p => Assert.Equal(645.83m, p.Interest));
        Assert.Equal(D("2028-10-30"), s[^1].From);
        Assert.Equal(318.49m, s[^1].Interest); // 15 days: 1,00,000 × 7.75% × 15 / 365
    }

    [Fact]
    public void Quarterly_payout_and_month_ends_behave()
    {
        var s = FdMath.PayoutSchedule(100_000m, 8.25m, "QUARTERLY", D("2027-01-31"), D("2028-01-31"));
        Assert.Equal(4, s.Count);
        Assert.Equal(2062.50m, s[0].Interest);
        Assert.Equal(D("2027-04-30"), s[0].To); // 31 January + 3 months falls on the last day of April
    }

    [Fact]
    public void Age_is_counted_on_the_birthday()
    {
        Assert.Equal(59, FdMath.AgeOn(D("1966-12-16"), D("2026-12-15")));
        Assert.Equal(60, FdMath.AgeOn(D("1966-12-15"), D("2026-12-15")));
    }
}
