namespace Sangha.Core.Loans;

public sealed record EmiRow(int Seq, DateOnly DueOn, decimal Emi, decimal Interest, decimal Principal, decimal Balance);

/// <summary>What a member loan owes on a day: interest on the outstanding, penal on late instalments, and the arrears.</summary>
public sealed record TermDues(DateOnly AsOf, decimal Outstanding, decimal Interest, decimal Penal, decimal OverduePrincipal, int EmisOverdue,
    int DaysOverdue, decimal DueNow, decimal ToClose, DateOnly? NextDueOn, decimal NextEmi);

public sealed record TermSplit(decimal Penal, decimal Interest, decimal Principal);

/// <summary>
/// Monthly instalments on the reducing balance. The EMI schedule sets what should be repaid by each date; interest is
/// charged on the actual outstanding for the actual days (a year of 365), so paying early or late changes the interest,
/// and each instalment's principal left unpaid after its due date carries penal interest until it is paid.
/// </summary>
public static class TermLoanMath
{
    public static decimal Round(decimal v) => Math.Round(v, 2, MidpointRounding.AwayFromZero);

    /// <summary>EMI rounded up to the rupee: P·r·(1+r)^n / ((1+r)^n − 1), r = yearly rate ÷ 1200.</summary>
    public static decimal Emi(decimal amount, decimal ratePercent, int months)
    {
        if (months <= 0) return 0;
        if (ratePercent <= 0) return Math.Ceiling(amount / months);
        var r = (double)ratePercent / 1200.0;
        var f = Math.Pow(1 + r, months);
        return Math.Ceiling((decimal)((double)amount * r * f / (f - 1)));
    }

    /// <summary>The planned schedule: each month's interest on the balance, the rest of the EMI to principal; the last EMI clears the balance.</summary>
    public static IReadOnlyList<EmiRow> Schedule(decimal amount, decimal ratePercent, int months, DateOnly sanctionedOn)
    {
        var emi = Emi(amount, ratePercent, months);
        var rows = new List<EmiRow>();
        var balance = amount;
        for (var k = 1; k <= months; k++)
        {
            var interest = Round(balance * ratePercent / 1200m);
            var principal = k == months ? balance : Math.Min(balance, emi - interest);
            balance -= principal;
            rows.Add(new EmiRow(k, sanctionedOn.AddMonths(k), principal + interest, interest, principal, balance));
        }
        return rows;
    }

    public static decimal SimpleInterest(decimal principal, decimal ratePercent, int days) =>
        days <= 0 || principal <= 0 ? 0 : Round(principal * ratePercent / 100m * days / 365m);

    /// <summary>Principal the schedule expected repaid by <paramref name="day"/>.</summary>
    public static decimal ScheduledPrincipal(IReadOnlyList<EmiRow> schedule, DateOnly day) => schedule.Where(r => r.DueOn <= day).Sum(r => r.Principal);

    /// <summary>
    /// Dues on <paramref name="asOf"/>. Principal repaid covers instalments in order; whatever of an instalment's principal is still
    /// uncovered after its due date carries penal interest from that date (or from the last payment, if later).
    /// </summary>
    public static TermDues Dues(IReadOnlyList<EmiRow> schedule, decimal outstanding, decimal principalRepaid, decimal ratePercent, decimal penalRate,
        DateOnly accruedTill, decimal interestCarry, decimal penalCarry, DateOnly asOf)
    {
        var days = Math.Max(0, asOf.DayNumber - accruedTill.DayNumber);
        var interest = interestCarry + SimpleInterest(outstanding, ratePercent, days);
        decimal penal = penalCarry, covered = principalRepaid, overdue = 0;
        var emisOverdue = 0;
        DateOnly? oldest = null;
        foreach (var r in schedule)
        {
            var uncovered = Math.Max(0, r.Principal - covered);
            covered = Math.Max(0, covered - r.Principal);
            if (uncovered <= 0 || r.DueOn >= asOf) continue;
            overdue += uncovered;
            emisOverdue++;
            oldest ??= r.DueOn;
            var from = r.DueOn > accruedTill ? r.DueOn : accruedTill;
            penal += SimpleInterest(uncovered, penalRate, asOf.DayNumber - from.DayNumber);
        }
        overdue = Math.Min(overdue, outstanding);
        var next = schedule.FirstOrDefault(r => r.DueOn >= asOf && ScheduledPrincipal(schedule, r.DueOn) > principalRepaid);
        return new TermDues(asOf, outstanding, interest, penal, overdue, emisOverdue, oldest is { } o ? asOf.DayNumber - o.DayNumber : 0,
            overdue + interest + penal, outstanding + interest + penal, next?.DueOn, next?.Emi ?? 0);
    }

    /// <summary>A payment goes to penal interest, then interest, then principal.</summary>
    public static TermSplit Split(decimal amount, TermDues d)
    {
        var penal = Math.Min(amount, d.Penal);
        var interest = Math.Min(amount - penal, d.Interest);
        var principal = Math.Min(amount - penal - interest, d.Outstanding);
        return new TermSplit(penal, interest, principal);
    }
}
