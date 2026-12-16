using Npgsql;

namespace Sangha.Core.Common;

/// <summary>
/// A business rule was broken. Carries a stable machine code for the UI
/// (which shows its own Kannada or English message for it) and an HTTP status.
/// </summary>
public sealed class DomainException(string code, string message, int status = 422) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;

    public static DomainException NotFound(string what) => new("NOT_FOUND", $"{what} not found", 404);
    public static DomainException Forbidden(string message = "You are not allowed to do this") => new("FORBIDDEN", message, 403);
    public static DomainException Conflict(string code, string message) => new(code, message, 409);
}

/// <summary>
/// Turns errors raised by the database's ledger rules into domain errors,
/// so the API returns a clear 4xx instead of a 500.
/// </summary>
public static class PgErrors
{
    private static readonly (string Fragment, string Code, int Status)[] Map =
    [
        ("does not balance", "UNBALANCED", 422),
        ("manual entries", "HEAD_NOT_MANUAL", 422),
        ("cannot move cash", "JOURNAL_CASH", 422),
        ("would go negative", "INSUFFICIENT_BALANCE", 422),
        ("is not open at this branch", "DAY_NOT_OPEN", 409),
        ("still open at this branch", "DAY_ALREADY_OPEN", 409),
        ("is not after the last day", "DAY_NOT_AFTER_LAST", 409),
        ("do not match their sub-ledger", "BOOKS_OUT_OF_BALANCE", 409),
        ("waiting for approval", "PENDING_APPROVALS", 409),
        ("cash not handed over", "CASH_NOT_HANDED_OVER", 409),
        ("belongs to another branch", "OTHER_BRANCH_ACCOUNT", 422),
        ("is itself a reversal", "ALREADY_REVERSAL", 409),
        ("cannot be changed or deleted", "IMMUTABLE", 409),
        ("chk_checker_not_maker", "CHECKER_IS_MAKER", 409),
        ("chk_request_checker", "CHECKER_IS_MAKER", 409),
        ("is FROZEN", "ACCOUNT_FROZEN", 422),
        ("is CLOSED", "ACCOUNT_CLOSED", 422),
    ];

    public static Exception Translate(PostgresException ex)
    {
        foreach (var (fragment, code, status) in Map)
        {
            if (ex.MessageText.Contains(fragment, StringComparison.OrdinalIgnoreCase)
                || (ex.ConstraintName ?? "").Equals(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return new DomainException(code, ex.MessageText, status);
            }
        }
        if (ex.SqlState == PostgresErrorCodes.UniqueViolation && ex.ConstraintName == "voucher_reverses_voucher_id_key")
        {
            return DomainException.Conflict("ALREADY_REVERSED", "This voucher has already been reversed");
        }
        return ex;
    }
}
