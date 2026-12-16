namespace Sangha.Core.Deposits;

/// <summary>
/// Recurring deposit arithmetic. Instalment k (from 1) is due k−1 months after opening. Each instalment grows
/// at the yearly rate compounded quarterly from the day it was due (or paid, if later) to maturity, so an RD
/// paid on time matures at P × Σ (1 + r/400)^(m/3) for m = n, n−1, …, 1 — the usual bank RD formula.
/// </summary>
public static class RdMath
{
    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    public static DateOnly DueOn(DateOnly opened, int seq) => opened.AddMonths(seq - 1);

    public static DateOnly Maturity(DateOnly opened, int months) => opened.AddMonths(months);

    /// <summary>Whole months from <paramref name="from"/> to <paramref name="to"/>, counted on the same day of the month.</summary>
    public static int WholeMonths(DateOnly from, DateOnly to)
    {
        if (to < from) return 0;
        var m = 0;
        while (from.AddMonths(m + 1) <= to) m++;
        return m;
    }

    /// <summary>How many instalments have fallen due by <paramref name="day"/>, the one due that day included.</summary>
    public static int DueCount(DateOnly opened, int months, DateOnly day) =>
        day < opened ? 0 : Math.Min(months, WholeMonths(opened, day) + 1);

    /// <summary>Months (or part of a month) an instalment is late: due 5 Jan and paid 10 Jan is one month, paid 6 Feb is two.</summary>
    public static int MonthsLate(DateOnly due, DateOnly paid)
    {
        var m = 0;
        while (due.AddMonths(m) < paid) m++;
        return m;
    }

    public static decimal Fine(decimal instalment, decimal per100, int monthsLate) =>
        monthsLate <= 0 || per100 <= 0 ? 0 : Round(instalment * per100 / 100m * monthsLate);

    /// <summary>Months from one date to another, whole months plus leftover days as a part of 30.</summary>
    public static decimal MonthsBetween(DateOnly from, DateOnly to)
    {
        if (to <= from) return 0;
        var whole = WholeMonths(from, to);
        var rest = to.DayNumber - from.AddMonths(whole).DayNumber;
        return whole + rest / 30m;
    }

    /// <summary>An amount grown for <paramref name="months"/> months, compounded quarterly.</summary>
    public static decimal GrowMonths(decimal amount, decimal ratePercent, decimal months)
    {
        if (months <= 0 || ratePercent <= 0) return amount;
        return amount * (decimal)Math.Pow(1 + (double)ratePercent / 400.0, (double)months / 3.0);
    }

    /// <summary>
    /// Months instalment <paramref name="seq"/> has to grow until <paramref name="until"/>. Counted from the opening date so that a due
    /// date pulled back to a month's end (30 Oct → 28 Feb) still earns whole months; a late instalment counts from the day it was paid.
    /// </summary>
    public static decimal MonthsToGrow(DateOnly opened, int seq, DateOnly paid, DateOnly until)
    {
        var due = DueOn(opened, seq);
        if (paid > due) return MonthsBetween(paid, until);
        var whole = WholeMonths(opened, until);
        var rest = until.DayNumber - opened.AddMonths(whole).DayNumber;
        return Math.Max(0, whole - (seq - 1) + rest / 30m);
    }

    /// <summary>What an RD paid fully on time is worth at maturity.</summary>
    public static decimal ExpectedMaturity(decimal instalment, int months, decimal ratePercent, DateOnly opened)
    {
        decimal total = 0;
        for (var k = 1; k <= months; k++) total += GrowMonths(instalment, ratePercent, months - k + 1);
        return Round(total);
    }

    /// <summary>Instalments actually paid, grown to <paramref name="until"/>.</summary>
    public static decimal Value(IEnumerable<(int Seq, decimal Amount, DateOnly Paid)> paid, DateOnly opened, decimal ratePercent, DateOnly until) =>
        Round(paid.Sum(p => GrowMonths(p.Amount, ratePercent, MonthsToGrow(opened, p.Seq, p.Paid, until))));
}
