namespace Sangha.Core.Loans;

/// <summary>What a gold loan owes on a day: interest and penal interest are worked out to that day and added to what was carried.</summary>
public sealed record GoldDues(DateOnly AsOf, decimal Principal, decimal Interest, decimal Penal, decimal Total, int Days, int OverdueDays,
    bool MinimumApplied);

/// <summary>How a payment is split: penal interest first, then interest, then principal.</summary>
public sealed record GoldSplit(decimal Penal, decimal Interest, decimal Principal, decimal PenalLeft, decimal InterestLeft);

/// <summary>Pure arithmetic for gold loans: valuation, fees and dues. Money is rounded half away from zero to paise.</summary>
public static class GoldMath
{
    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);
    public static decimal Round3(decimal v) => Math.Round(v, 3, MidpointRounding.AwayFromZero);

    /// <summary>Weight in 22 carat terms: 24 carat counts for more than its weight, 18 carat for less.</summary>
    public static decimal FineWeight(decimal netWeight, decimal carat) => Round3(netWeight * carat / 22m);

    /// <summary>
    /// The most that can be lent: the scheme's share of the gold's value, no more than the per-gram cap on the
    /// 22-carat weight, and no more than the scheme's largest loan. Rounded down to whole rupees.
    /// </summary>
    public static decimal Eligible(decimal goldValue, decimal maxLtv, decimal fineWeight, decimal? perGramCap, decimal? maxAmount)
    {
        var limit = goldValue * maxLtv / 100m;
        if (perGramCap is { } cap) limit = Math.Min(limit, fineWeight * cap);
        if (maxAmount is { } max) limit = Math.Min(limit, max);
        return Math.Floor(limit);
    }

    public static decimal ProcessingFee(decimal amount, decimal pct, decimal min) =>
        pct <= 0 ? 0 : Math.Max(Round(amount * pct / 100m), min);

    public static decimal SimpleInterest(decimal principal, decimal rate, int days) =>
        days <= 0 || principal <= 0 ? 0 : Round(principal * rate / 100m * days / 365m);

    /// <summary>
    /// Dues as on <paramref name="asOf"/>. Interest runs on the outstanding principal from <paramref name="accruedTill"/>;
    /// penal interest runs from the due date (or from accruedTill if later). When closing within the scheme's minimum
    /// days, interest for the minimum days is charged in all.
    /// </summary>
    public static GoldDues Dues(decimal outstanding, decimal rate, decimal penalRate, DateOnly sanctionedOn, DateOnly dueDate,
        DateOnly accruedTill, decimal interestCarry, decimal penalCarry, decimal interestPaidSoFar, int minDays, DateOnly asOf, bool closing)
    {
        var days = Math.Max(0, asOf.DayNumber - accruedTill.DayNumber);
        var interest = interestCarry + SimpleInterest(outstanding, rate, days);
        var overdueFrom = dueDate > accruedTill ? dueDate : accruedTill;
        var overdueDays = asOf > dueDate ? Math.Max(0, asOf.DayNumber - overdueFrom.DayNumber) : 0;
        var penal = penalCarry + SimpleInterest(outstanding, penalRate, overdueDays);

        var minimumApplied = false;
        if (closing && asOf.DayNumber - sanctionedOn.DayNumber < minDays)
        {
            // The minimum is on the amount lent, for the minimum days, less what was already paid
            var minimum = SimpleInterest(outstanding, rate, minDays) - interestPaidSoFar;
            if (minimum > interest) { interest = minimum; minimumApplied = true; }
        }
        var totalOverdue = asOf > dueDate ? Math.Max(0, asOf.DayNumber - dueDate.DayNumber) : 0;
        return new GoldDues(asOf, outstanding, interest, penal, outstanding + interest + penal, days, totalOverdue, minimumApplied);
    }

    /// <summary>Splits a payment: penal interest first, then interest, then principal.</summary>
    public static GoldSplit Split(decimal amount, GoldDues dues)
    {
        var left = amount;
        var penal = Math.Min(left, dues.Penal); left -= penal;
        var interest = Math.Min(left, dues.Interest); left -= interest;
        var principal = Math.Min(left, dues.Principal);
        return new GoldSplit(penal, interest, principal, dues.Penal - penal, dues.Interest - interest);
    }
}
