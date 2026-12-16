using Sangha.Core.Loans;

namespace Sangha.Tests;

/// <summary>Gold loan arithmetic: purity, the lending limit, interest, penal interest, the minimum and how payments split.</summary>
public sealed class GoldMathTests
{
    private static readonly DateOnly Sanctioned = new(2026, 10, 30), Due = new(2027, 10, 30);

    [Fact]
    public void Purity_converts_to_22_carat_weight()
    {
        Assert.Equal(19.500m, GoldMath.FineWeight(19.5m, 22));
        Assert.Equal(5.455m, GoldMath.FineWeight(5m, 24));   // 24 carat counts for more than its weight
        Assert.Equal(9.818m, GoldMath.FineWeight(12m, 18));  // 18 carat for less
    }

    [Fact]
    public void The_limit_is_the_smallest_of_value_share_per_gram_cap_and_scheme_maximum()
    {
        Assert.Equal(195000m, GoldMath.Eligible(276900m, 75, 19.5m, 10000, 500000));   // per-gram cap bites
        Assert.Equal(207675m, GoldMath.Eligible(276900m, 75, 19.5m, null, 500000));    // value share bites
        Assert.Equal(100000m, GoldMath.Eligible(276900m, 75, 19.5m, 10000, 100000));   // scheme maximum bites
        Assert.Equal(7612m, GoldMath.Eligible(10149.99m, 75, 0.7m, null, null));        // whole rupees, rounded down
    }

    [Fact]
    public void Fees_have_a_minimum()
    {
        Assert.Equal(250m, GoldMath.ProcessingFee(100000, 0.25m, 50));
        Assert.Equal(50m, GoldMath.ProcessingFee(8000, 0.25m, 50));
        Assert.Equal(0m, GoldMath.ProcessingFee(8000, 0, 50));
    }

    [Fact]
    public void Interest_runs_daily_and_penal_starts_after_the_due_date()
    {
        var d = GoldMath.Dues(100000, 11.5m, 2, Sanctioned, Due, Sanctioned, 0, 0, 0, 15, new DateOnly(2026, 12, 1), closing: false);
        Assert.Equal(32, d.Days);
        Assert.Equal(1008.22m, d.Interest);
        Assert.Equal(0m, d.Penal);

        // 16 days past the due date: penal interest on those 16 days only, plus what was carried
        var late = GoldMath.Dues(50000, 11.5m, 2, Sanctioned, Due, new DateOnly(2027, 10, 1), 10m, 0, 0, 15, new DateOnly(2027, 11, 15), closing: false);
        Assert.Equal(16, late.OverdueDays);
        Assert.Equal(10m + GoldMath.SimpleInterest(50000, 11.5m, 45), late.Interest);
        Assert.Equal(GoldMath.SimpleInterest(50000, 2, 16), late.Penal);
    }

    [Fact]
    public void Closing_early_charges_the_minimum_days()
    {
        var d = GoldMath.Dues(20000, 11.5m, 2, Sanctioned, Due, Sanctioned, 0, 0, 0, 15, Sanctioned, closing: true);
        Assert.True(d.MinimumApplied);
        Assert.Equal(94.52m, d.Interest);
        Assert.Equal(20094.52m, d.Total);
        // Not when only paying part
        Assert.Equal(0m, GoldMath.Dues(20000, 11.5m, 2, Sanctioned, Due, Sanctioned, 0, 0, 0, 15, Sanctioned, closing: false).Interest);
    }

    [Fact]
    public void Payments_clear_penal_then_interest_then_principal()
    {
        var dues = new GoldDues(Due, 10000, 300, 50, 10350, 30, 5, false);
        var s = GoldMath.Split(200, dues);
        Assert.Equal((50m, 150m, 0m, 0m, 150m), (s.Penal, s.Interest, s.Principal, s.PenalLeft, s.InterestLeft));
        var all = GoldMath.Split(1350, dues);
        Assert.Equal((50m, 300m, 1000m), (all.Penal, all.Interest, all.Principal));
    }
}
