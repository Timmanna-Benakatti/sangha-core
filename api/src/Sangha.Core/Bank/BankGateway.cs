using System.Globalization;
using System.Security.Cryptography;

namespace Sangha.Core.Bank;

/// <summary>What the software tells the bank to pay.</summary>
public sealed record PaymentOrder(long PaymentId, string Reference, decimal Amount, string ToAccount, string ToIfsc, string ToName, string Narration);

/// <summary>The bank's first answer to a payment: taken (with its reference and the mode it chose), or refused at once.</summary>
public sealed record SendResult(bool Accepted, string? BankRef, string? Mode, string? Reason);

/// <summary>Where a payment stands at the bank. Status: PENDING, PAID, FAILED or RETURNED.</summary>
public sealed record PaymentStatus(string Status, string? Utr, string? Mode, string? Reason);

/// <summary>Penny drop: does the account exist, and in whose name. Status: FOUND or INVALID.</summary>
public sealed record AccountCheck(string Status, string? NameAtBank, string? Reference, string? Reason);

/// <summary>The sangha's connection: which bank, how, and the keys the bank gave.</summary>
public sealed record BankConnection(string Provider, string Mode, string? AccountNo, string? Ifsc, string? ClientId, string? ClientSecret, string? ApiBaseUrl);

/// <summary>
/// One way to talk to the sangha's bank. ICICI and Axis each get a live connector once the bank shares its specifications
/// (after the NDA); until then the simulator answers as the bank would, so every screen and posting can be built and tried.
/// </summary>
public interface IBankGateway
{
    Task<AccountCheck> VerifyAccountAsync(BankConnection c, string accountNo, string ifsc, string holderName, CancellationToken ct);
    Task<SendResult> SendAsync(BankConnection c, PaymentOrder order, CancellationToken ct);
    Task<PaymentStatus> StatusAsync(BankConnection c, string bankRef, string toAccount, DateTimeOffset sentAt, CancellationToken ct);
}

/// <summary>
/// Answers as ICICI or Axis would, with made-up references in each bank's style. Account numbers ending in certain digits
/// play out the cases staff need to practise:
/// 1111 = no such account (penny drop) · 2222 = account in another name · 0000 = payment fails (account closed) ·
/// 3333 = IMPS fails; ICICI falls back to NEFT, Axis fails · 9999 = paid, then returned by the member's bank.
/// A payment shows as paid a few seconds after it is sent, as IMPS does.
/// </summary>
public sealed class SimulatedBankGateway : IBankGateway
{
    public static readonly TimeSpan SettleAfter = TimeSpan.FromSeconds(3);

    private static string Prefix(BankConnection c) => c.Provider == "AXIS" ? "UTIB" : "ICIC";
    private static string Digits(int n) => string.Concat(Enumerable.Range(0, n).Select(_ => RandomNumberGenerator.GetInt32(10).ToString(CultureInfo.InvariantCulture)));
    private static bool Ends(string account, string tail) => account.EndsWith(tail, StringComparison.Ordinal);

    public Task<AccountCheck> VerifyAccountAsync(BankConnection c, string accountNo, string ifsc, string holderName, CancellationToken ct)
    {
        var reference = $"{Prefix(c)}PD{Digits(10)}";
        if (Ends(accountNo, "1111")) return Task.FromResult(new AccountCheck("INVALID", null, reference, "No such account at this bank"));
        var name = Ends(accountNo, "2222") ? "R K NAIK" : holderName.Trim().ToUpperInvariant();
        return Task.FromResult(new AccountCheck("FOUND", name, reference, null));
    }

    public Task<SendResult> SendAsync(BankConnection c, PaymentOrder order, CancellationToken ct)
    {
        // RTGS for 2 lakh and above; below that IMPS, which pays within seconds at any hour
        var mode = order.Amount >= 200000m ? "RTGS" : "IMPS";
        if (mode == "IMPS" && Ends(order.ToAccount, "3333"))
        {
            if (c.Provider != "ICICI") return Task.FromResult(new SendResult(false, null, mode, "IMPS not available for this account"));
            mode = "NEFT"; // ICICI Composite Pay tries the next mode on its own
        }
        // The mode travels inside the reference, so a status check knows it
        return Task.FromResult(new SendResult(true, $"{Prefix(c)}{mode}{Digits(10)}", mode, null));
    }

    public Task<PaymentStatus> StatusAsync(BankConnection c, string bankRef, string toAccount, DateTimeOffset sentAt, CancellationToken ct)
    {
        var mode = bankRef.Length >= 8 ? bankRef.Substring(4, 4) : null;
        if (DateTimeOffset.UtcNow - sentAt < SettleAfter) return Task.FromResult(new PaymentStatus("PENDING", null, mode, null));
        if (Ends(toAccount, "0000")) return Task.FromResult(new PaymentStatus("FAILED", null, mode, "Beneficiary account closed"));
        var utr = $"{Prefix(c)}{Digits(12)}";
        if (Ends(toAccount, "9999")) return Task.FromResult(new PaymentStatus("RETURNED", utr, mode, "Returned by the beneficiary bank: name does not match"));
        return Task.FromResult(new PaymentStatus("PAID", utr, mode, null));
    }
}

/// <summary>
/// The live connector for ICICI or Axis. Built once the bank shares its API specifications, keys and test access;
/// until then LIVE mode cannot be switched on, so this is never reached.
/// </summary>
public sealed class LiveBankGateway : IBankGateway
{
    private static Exception NotReady(BankConnection c) =>
        new Common.DomainException("BANK_NOT_READY", $"The live {c.Provider} connection is built once {c.Provider} shares its API specifications. Use simulation until then.");

    public Task<AccountCheck> VerifyAccountAsync(BankConnection c, string accountNo, string ifsc, string holderName, CancellationToken ct) => throw NotReady(c);
    public Task<SendResult> SendAsync(BankConnection c, PaymentOrder order, CancellationToken ct) => throw NotReady(c);
    public Task<PaymentStatus> StatusAsync(BankConnection c, string bankRef, string toAccount, DateTimeOffset sentAt, CancellationToken ct) => throw NotReady(c);
}
