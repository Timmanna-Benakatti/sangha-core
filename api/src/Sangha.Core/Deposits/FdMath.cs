namespace Sangha.Core.Deposits;

public sealed record PayoutPeriod(int No, DateOnly From, DateOnly To, decimal Interest);

/// <summary>
/// The interest rules for fixed deposits, as printed on the scheme sheet:
/// <list type="bullet">
/// <item>Under 182 days: simple interest, days/365.</item>
/// <item>From 182 days, cumulative: compounded every three months; the days after the last full quarter earn simple interest.</item>
/// <item>Monthly or quarterly payout: rate/12 or rate/4 of the principal per full period; the last broken period by days.</item>
/// </list>
/// Amounts are rounded to paise only at the end of each figure, half away from zero.
/// </summary>
public static class FdMath
{
    public const int SimpleBelowDays = 182;

    public static DateOnly Maturity(DateOnly opened, int? months, int? days) =>
        months is > 0 ? opened.AddMonths(months.Value) : opened.AddDays(days ?? 0);

    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>Interest a deposit earns from <paramref name="from"/> to <paramref name="to"/> when nothing is paid out on the way.</summary>
    public static decimal CumulativeInterest(decimal principal, decimal ratePercent, DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber;
        if (days <= 0 || ratePercent <= 0) return 0;
        var r = ratePercent / 100m;
        if (days < SimpleBelowDays) return Round(principal * r * days / 365m);

        // Quarters are counted from the opening date (not step by step), so a deposit opened on the 30th stays on the 30th after February
        var amount = principal;
        var quarters = 0;
        while (from.AddMonths(3 * (quarters + 1)) <= to)
        {
            amount *= 1 + r / 4m;
            quarters++;
        }
        var rest = to.DayNumber - from.AddMonths(3 * quarters).DayNumber;
        amount += amount * r * rest / 365m;
        return Round(amount - principal);
    }

    public static decimal SimpleInterest(decimal principal, decimal ratePercent, DateOnly from, DateOnly to)
    {
        var days = to.DayNumber - from.DayNumber;
        return days <= 0 ? 0 : Round(principal * ratePercent / 100m * days / 365m);
    }

    /// <summary>Every payout of a monthly or quarterly FD, ending with the broken period up to maturity.</summary>
    public static IReadOnlyList<PayoutPeriod> PayoutSchedule(decimal principal, decimal ratePercent, string mode, DateOnly opened, DateOnly maturity)
    {
        var months = mode == "MONTHLY" ? 1 : 3;
        var perPeriod = Round(principal * ratePercent / 100m * months / 12m);
        var list = new List<PayoutPeriod>();
        var n = 0;
        var d = opened;
        while (opened.AddMonths(months * (n + 1)) <= maturity)
        {
            var next = opened.AddMonths(months * (n + 1));
            list.Add(new PayoutPeriod(++n, d, next, perPeriod));
            d = next;
        }
        if (d < maturity) list.Add(new PayoutPeriod(++n, d, maturity, SimpleInterest(principal, ratePercent, d, maturity)));
        return list;
    }

    /// <summary>Total interest the FD earns over its full term at the contracted rate.</summary>
    public static decimal ContractInterest(decimal principal, decimal ratePercent, string mode, DateOnly opened, DateOnly maturity) =>
        mode == "CUMULATIVE"
            ? CumulativeInterest(principal, ratePercent, opened, maturity)
            : PayoutSchedule(principal, ratePercent, mode, opened, maturity).Sum(p => p.Interest);

    /// <summary>Interest earned when closed early after <paramref name="to"/>: payout deposits earn simple interest, cumulative ones compound.</summary>
    public static decimal EarnedInterest(decimal principal, decimal ratePercent, string mode, DateOnly from, DateOnly to) =>
        mode == "CUMULATIVE" ? CumulativeInterest(principal, ratePercent, from, to) : SimpleInterest(principal, ratePercent, from, to);

    public static int AgeOn(DateOnly dob, DateOnly on) => on.Year - dob.Year - (on < dob.AddYears(on.Year - dob.Year) ? 1 : 0);
}
