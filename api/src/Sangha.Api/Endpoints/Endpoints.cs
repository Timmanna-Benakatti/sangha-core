using Sangha.Api.Backups;
using Sangha.Api.Infrastructure;
using Sangha.Api.Users;
using Sangha.Core.Accounts;
using Sangha.Core.Common;
using Sangha.Core.Data;
using Sangha.Core.Deposits;
using Sangha.Core.Ledger;
using Sangha.Core.Loans;
using Sangha.Core.Members;
using Sangha.Core.Platform;
using Sangha.Core.Products;
using Sangha.Core.Reports;
using Sangha.Core.Settings;

namespace Sangha.Api.Endpoints;

public sealed record PrintedRequest(string? Copies);
public sealed record LoginRequest(string Sangha, string Username, string Password);
public sealed record OpenDayRequest(DateOnly BusinessDate);
public sealed record ReasonRequest(string Reason);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record LogoutRequest(string? Reason);

public static class Endpoints
{
    public static void MapSanghaApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------------- Auth ----------------
        api.MapPost("/auth/login", async (LoginRequest req, Db db, TokenService tokens, HttpContext http) =>
        {
            if (string.IsNullOrWhiteSpace(req.Sangha) || string.IsNullOrWhiteSpace(req.Username) || string.IsNullOrEmpty(req.Password))
                throw new DomainException("VALIDATION", "Sangha, username and password are required", 400);

            var invalid = new DomainException("INVALID_LOGIN", "Wrong sangha, username or password", 401);
            var sangha = await db.FindSanghaAsync(req.Sangha) ?? throw invalid;
            if (sangha.Status != "ACTIVE") throw DomainException.Forbidden("This sangha is not active");

            await using var conn = await db.OpenTenantAsync(sangha.Code);
            await conn.TagClientAsync(http);
            var user = await IdentityStore.FindUserAsync(conn, req.Username);
            if (user is null)
            {
                // Unknown usernames are logged too: many of them in a row means someone is guessing
                await Audit.WriteAsync(conn, null, (long?)null, null, "LOGIN_FAILED",
                    details: new { reason = "UNKNOWN_USER", username = req.Username.Trim()[..Math.Min(60, req.Username.Trim().Length)] });
                throw invalid;
            }
            if (user.Status == "LOCKED")
            {
                await Audit.WriteAsync(conn, null, user.Id, null, "LOGIN_FAILED", details: new { reason = "LOCKED" });
                throw new DomainException("ACCOUNT_LOCKED", "Too many wrong passwords; ask the administrator to unlock your account", 423);
            }
            if (user.Status != "ACTIVE")
            {
                await Audit.WriteAsync(conn, null, user.Id, null, "LOGIN_FAILED", details: new { reason = "INACTIVE" });
                throw invalid;
            }
            if (!Passwords.Verify(user.PasswordHash, req.Password))
            {
                var locked = await IdentityStore.RecordFailedLoginAsync(conn, user.Id);
                await Audit.WriteAsync(conn, null, user.Id, null, "LOGIN_FAILED", details: new { reason = "WRONG_PASSWORD" });
                if (locked)
                    await Audit.WriteAsync(conn, null, user.Id, null, "ACCOUNT_LOCKED", details: new { attempts = IdentityStore.MaxFailedLogins });
                throw invalid;
            }
            await IdentityStore.RecordSuccessfulLoginAsync(conn, user.Id);
            await Audit.WriteAsync(conn, null, user.Id, null, "LOGIN");

            var (token, expiresAt) = tokens.Issue(sangha.Code, user);
            var branches = await IdentityStore.BranchesAsync(conn, user.Id);
            var profile = await IdentityStore.ProfileAsync(conn);
            return Results.Ok(new
            {
                token,
                expiresAt,
                sangha = new { code = sangha.Code, profile.NameEn, profile.NameKn },
                user = new { user.Id, user.Username, user.FullName, user.PreferredLang, user.MustChangePassword },
                branches
            });
        }).AllowAnonymous().RequireRateLimiting("login");

        var secured = api.MapGroup("").RequireAuthorization();
        secured.MapBackups();
        secured.MapPigmy();
        secured.MapSms();
        secured.MapCheques();
        api.MapObservability(secured);
        api.MapBank(secured);

        // Signing out (or being signed out after being idle) is recorded; the token simply expires
        secured.MapPost("/auth/logout", async (LogoutRequest? req, ApiContext ctx) =>
        {
            var conn = await ctx.ConnectionAsync();
            var reason = req?.Reason?.ToUpperInvariant() == "IDLE" ? "IDLE" : "USER";
            await Audit.WriteAsync(conn, null, ctx.UserId, null, "LOGOUT", details: new { reason });
            return Results.NoContent();
        });

        secured.MapPost("/auth/change-password", async (ChangePasswordRequest req, ApiContext ctx) =>
        {
            var conn = await ctx.ConnectionAsync();
            var user = await IdentityStore.GetUserAsync(conn, ctx.UserId) ?? throw DomainException.Forbidden();
            if (user.Status != "ACTIVE") throw DomainException.Forbidden("Your account is not active");
            if (!Passwords.Verify(user.PasswordHash, req.CurrentPassword))
                throw new DomainException("INVALID_LOGIN", "Current password is wrong", 400);
            Passwords.EnsureStrong(req.NewPassword, user.Username);
            if (req.NewPassword == req.CurrentPassword) throw new DomainException("WEAK_PASSWORD", "Choose a password different from the current one");
            await IdentityStore.SetPasswordHashAsync(conn, user.Id, Passwords.Hash(req.NewPassword));
            await Audit.WriteAsync(conn, null, user.Id, null, "PASSWORD_CHANGED");
            return Results.NoContent();
        });

        secured.MapGet("/session", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            var user = await IdentityStore.GetUserAsync(conn, rc.UserId);
            var branch = (await IdentityStore.BranchesAsync(conn, rc.UserId)).First(b => b.Id == rc.BranchId);
            var profile = await IdentityStore.ProfileAsync(conn);
            return Results.Ok(new
            {
                sangha = profile,
                user = new { user!.Id, user.Username, user.FullName, user.PreferredLang },
                branch,
                day = await DayService.CurrentAsync(conn, rc.BranchId)
            });
        });

        // ---------------- Business day ----------------
        secured.MapPost("/day/open", async (OpenDayRequest req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DayService.OpenAsync(conn, rc, req.BusinessDate));
        });

        // ---------------- Cash: safe, drawers and the day-end handover ----------------
        secured.MapGet("/cash/position", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await CashService.PositionAsync(conn, rc));
        });
        secured.MapGet("/cash/handovers", async (DateOnly date, long? cashierId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await CashService.HandoversAsync(conn, rc, date, cashierId));
        });
        secured.MapPost("/cash/handovers", async (CashCount req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await CashService.SubmitAsync(conn, rc, req));
        });
        secured.MapPost("/cash/handovers/{id:long}/accept", async (long id, CashDecision req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await CashService.AcceptAsync(conn, rc, id, req));
        });
        secured.MapPost("/cash/handovers/{id:long}/return", async (long id, CashDecision req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await CashService.ReturnAsync(conn, rc, id, req));
        });
        secured.MapPost("/cash/issue", async (CashIssueInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await CashService.IssueAsync(conn, rc, req));
        });

        // ---------------- Recurring deposits ----------------
        secured.MapGet("/rd/schemes", async (ApiContext ctx) =>
        {
            var (conn, _) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.SchemesAsync(conn));
        });
        secured.MapPost("/rd/schemes", async (RdScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.SaveSchemeAsync(conn, rc, null, req));
        });
        secured.MapPut("/rd/schemes/{code}", async (string code, RdScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.SaveSchemeAsync(conn, rc, code.ToUpperInvariant(), req));
        });
        secured.MapPost("/rd/quote", async (RdQuoteInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.QuoteAsync(conn, rc, req));
        });
        secured.MapPost("/rd", async (RdOpenInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.OpenAsync(conn, rc, req));
        });
        secured.MapGet("/rd", async (string? view, string? q, string? scheme, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.ListAsync(conn, rc, new RdListQuery(view, q, scheme)));
        });
        secured.MapGet("/rd/{accountNo}", async (string accountNo, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.GetAsync(conn, rc, accountNo));
        });
        secured.MapPost("/rd/{accountNo}/pay", async (string accountNo, RdPayInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.PayAsync(conn, rc, accountNo, req));
        });
        secured.MapPost("/rd/{accountNo}/allow", async (string accountNo, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.AllowAsync(conn, rc, accountNo));
        });
        secured.MapPost("/rd/{accountNo}/close", async (string accountNo, RdCloseInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await RdService.CloseAsync(conn, rc, accountNo, req));
        });

        // ---------------- Member loans with sureties ----------------
        secured.MapGet("/loans/schemes", async (ApiContext ctx) =>
        {
            var (conn, _) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.SchemesAsync(conn));
        });
        secured.MapPost("/loans/schemes", async (LnScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.SaveSchemeAsync(conn, rc, null, req));
        });
        secured.MapPut("/loans/schemes/{code}", async (string code, LnScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.SaveSchemeAsync(conn, rc, code.ToUpperInvariant(), req));
        });
        secured.MapPost("/loans/quote", async (LnQuoteInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.QuoteAsync(conn, rc, req));
        });
        secured.MapPost("/loans", async (LnApplyInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.ApplyAsync(conn, rc, req));
        });
        secured.MapGet("/loans", async (string? view, string? q, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.ListAsync(conn, rc, view, q));
        });
        secured.MapGet("/loans/{id:long}", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.GetAsync(conn, rc, id));
        });
        secured.MapPost("/loans/{id:long}/pay", async (long id, LnPayInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.PayAsync(conn, rc, id, req));
        });
        secured.MapPost("/loans/{id:long}/close", async (long id, LnCloseInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.CloseAsync(conn, rc, id, req));
        });
        secured.MapGet("/members/{memberId:long}/guarantees", async (long memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await TermLoanService.GuaranteesAsync(conn, rc, memberId));
        });

        // ---------------- Loans against deposits ----------------
        secured.MapGet("/dl/settings", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.SettingsAsync(conn, rc));
        });
        secured.MapPut("/dl/settings", async (DlSettings req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.SaveSettingsAsync(conn, rc, req));
        });
        secured.MapGet("/dl/quote", async (string deposit, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.QuoteAsync(conn, rc, deposit));
        });
        secured.MapGet("/dl/lien/{deposit}", async (string deposit, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            var lien = await DepositLoanService.LienAsync(conn, rc, deposit);
            return lien is null ? Results.NoContent() : Results.Ok(lien);
        });
        secured.MapPost("/dl", async (DlOpenInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.OpenAsync(conn, rc, req));
        });
        secured.MapGet("/dl", async (string? view, string? q, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.ListAsync(conn, rc, view, q));
        });
        secured.MapGet("/dl/{id:long}", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.GetAsync(conn, rc, id));
        });
        secured.MapPost("/dl/{id:long}/pay", async (long id, DlPayInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.PayAsync(conn, rc, id, req));
        });
        secured.MapPost("/dl/{id:long}/close", async (long id, DlCloseInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DepositLoanService.CloseAsync(conn, rc, id, req));
        });

        // ---------------- Savings interest ----------------
        secured.MapGet("/savings/interest/settings", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SavingsInterestService.SettingsAsync(conn, rc));
        });
        secured.MapPut("/savings/interest/settings", async (SavingsInterestSettingsInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SavingsInterestService.SaveSettingsAsync(conn, rc, req));
        });
        secured.MapGet("/savings/interest/preview", async (DateOnly? periodTo, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SavingsInterestService.PreviewAsync(conn, rc, periodTo));
        });
        secured.MapGet("/savings/interest/runs", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SavingsInterestService.RunsAsync(conn, rc));
        });
        secured.MapPost("/savings/interest/runs", async (InterestPostInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SavingsInterestService.PostAsync(conn, rc, req));
        });
        secured.MapGet("/savings/interest/runs/{id:long}", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SavingsInterestService.RunAsync(conn, rc, id));
        });
        secured.MapPost("/savings/interest/runs/{id:long}/reverse", async (long id, InterestReverseInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SavingsInterestService.ReverseAsync(conn, rc, id, req));
        });

        secured.MapPost("/day/close", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DayService.CloseAsync(conn, rc));
        });

        // ---------------- Members ----------------
        secured.MapGet("/members", async (string? q, int? page, int? pageSize, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.SearchAsync(conn, rc, q, page ?? 1, pageSize ?? 20));
        });

        secured.MapGet("/members/list", async (string? q, string? status, short? branchId, DateOnly? joinedFrom, DateOnly? joinedTo,
            long? addedBy, int? page, int? pageSize, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.ListAsync(conn, rc, new MemberFilter(q, status, branchId, joinedFrom, joinedTo, addedBy), page ?? 1, pageSize ?? 20));
        });

        secured.MapGet("/members/export", async (string? q, string? status, short? branchId, DateOnly? joinedFrom, DateOnly? joinedTo,
            long? addedBy, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            var csv = await MemberService.ExportCsvAsync(conn, rc, new MemberFilter(q, status, branchId, joinedFrom, joinedTo, addedBy));
            return Results.File(csv, "text/csv; charset=utf-8", $"members-{DateTime.Now:yyyyMMdd-HHmm}.csv");
        });

        secured.MapGet("/members/filters", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.FilterOptionsAsync(conn, rc));
        });

        secured.MapPost("/members", async (AdmitMember req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            var member = await MemberService.AdmitAsync(conn, rc, req);
            return Results.Created($"/api/members/{member.Id}", member);
        });

        secured.MapGet("/members/duplicates", async (string? phone, DateOnly? dateOfBirth, string? aadhaarLast4, string? name, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.DuplicatesAsync(conn, rc, phone, dateOfBirth, aadhaarLast4, name));
        });

        secured.MapGet("/members/{memberId:long}/documents/{kind}", async (long memberId, string kind, ApiContext ctx, HttpResponse response) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            var (content, contentType) = await MemberService.DocumentAsync(conn, rc, memberId, kind);
            response.Headers.CacheControl = "private, no-store";
            return Results.File(content, contentType);
        });

        secured.MapPut("/members/{memberId:long}/personal", async (long memberId, EditPersonal req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.EditPersonalAsync(conn, rc, memberId, req));
        });

        secured.MapPut("/members/{memberId:long}/addresses", async (long memberId, EditAddresses req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.EditAddressesAsync(conn, rc, memberId, req));
        });

        secured.MapPut("/members/{memberId:long}/family", async (long memberId, EditFamily req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.EditFamilyAsync(conn, rc, memberId, req));
        });

        secured.MapPut("/members/{memberId:long}/references", async (long memberId, EditReferences req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.EditReferencesAsync(conn, rc, memberId, req));
        });

        secured.MapPut("/members/{memberId:long}/bank", async (long memberId, EditBank req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.EditBankAsync(conn, rc, memberId, req));
        });

        secured.MapPut("/members/{memberId:long}/documents", async (long memberId, DocumentInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            await MemberService.SaveDocumentAsync(conn, rc, memberId, req);
            return Results.NoContent();
        });

        secured.MapGet("/members/{memberId:long}/closure", async (long memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.ClosurePreviewAsync(conn, rc, memberId));
        });

        secured.MapPost("/members/{memberId:long}/closure", async (long memberId, CloseMembership req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.RequestClosureAsync(conn, rc, memberId, req));
        });

        secured.MapGet("/settings/admission-charges", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AdmissionCharges.ListAsync(conn, rc));
        });

        secured.MapPut("/settings/admission-charges/{code}", async (string code, UpdateAdmissionCharge req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AdmissionCharges.UpdateAsync(conn, rc, code.ToUpperInvariant(), req));
        });

        secured.MapGet("/members/{memberId:long}/passbook", async (long memberId, DateOnly? from, DateOnly? to, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.PassbookAsync(conn, rc, memberId, from, to));
        });

        secured.MapGet("/members/{memberId:long}/activity", async (long memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.ActivityAsync(conn, rc, memberId));
        });

        secured.MapGet("/members/{memberId:long}/savings", async (long memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.SavingsOpenInfoAsync(conn, rc, memberId));
        });

        secured.MapPost("/members/{memberId:long}/savings", async (long memberId, OpenSavings req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.OpenSavingsAsync(conn, rc, memberId, req));
        });

        secured.MapPost("/members/{memberId:long}/notes", async (long memberId, NoteInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.AddNoteAsync(conn, rc, memberId, req));
        });

        secured.MapGet("/members/{memberId:long}/same-mobile", async (long memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.SameMobileAsync(conn, rc, memberId));
        });

        secured.MapGet("/members/{memberId:long}", async (long memberId, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await MemberService.GetAsync(conn, rc, memberId));
        });

        secured.MapGet("/products", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await ProductService.ActiveAsync(conn, rc));
        });

        // ---------------- Accounts and counter ----------------
        secured.MapGet("/accounts/{accountNo}", async (string accountNo, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.GetAsync(conn, rc, accountNo));
        });

        secured.MapGet("/accounts/{accountNo}/statement", async (string accountNo, DateOnly? from, DateOnly? to, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.StatementAsync(conn, rc, accountNo, from, to));
        });

        secured.MapPost("/accounts/{accountNo}/deposits", async (string accountNo, CashTxn req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.DepositAsync(conn, rc, accountNo, req));
        });

        secured.MapPost("/accounts/{accountNo}/withdrawals", async (string accountNo, CashTxn req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.WithdrawAsync(conn, rc, accountNo, req));
        });

        secured.MapGet("/teller/drawer", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.DrawerAsync(conn, rc));
        });

        // ---------------- Approvals and reversals ----------------
        secured.MapGet("/approvals", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.PendingApprovalsAsync(conn, rc));
        });

        secured.MapPost("/approvals/{id:long}/approve", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.ApproveAsync(conn, rc, id));
        });

        secured.MapPost("/approvals/{id:long}/reject", async (long id, ReasonRequest req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            await AccountService.RejectAsync(conn, rc, id, req.Reason);
            return Results.NoContent();
        });

        // ---------------- Sangha profile ----------------
        secured.MapGet("/settings/profile", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SanghaProfileService.GetAsync(conn, rc));
        });
        secured.MapPut("/settings/profile", async (ProfileUpdate req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SanghaProfileService.UpdateAsync(conn, rc, req));
        });
        secured.MapPut("/settings/branches/{id:long}", async (long id, BranchUpdate req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SanghaProfileService.UpdateBranchAsync(conn, rc, id, req));
        });
        secured.MapGet("/settings/profile/logo", async (ApiContext ctx, HttpResponse response) =>
        {
            var (conn, _) = await ctx.ForBranchAsync();
            var logo = await SanghaProfileService.LogoAsync(conn);
            if (logo is null) return Results.NotFound();
            response.Headers.CacheControl = "private, max-age=86400";
            return Results.File(logo.Value.Bytes, logo.Value.Mime);
        });
        secured.MapPut("/settings/profile/logo", async (LogoInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SanghaProfileService.SetLogoAsync(conn, rc, req));
        });
        secured.MapDelete("/settings/profile/logo", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SanghaProfileService.SetLogoAsync(conn, rc, null));
        });

        secured.MapPost("/settings/branches", async (NewBranch req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await SanghaProfileService.AddBranchAsync(conn, rc, req));
        });

        // ---------------- Fixed deposits ----------------
        secured.MapGet("/fd/schemes", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            rc.Require("member.view");
            return Results.Ok(await FdService.SchemesAsync(conn));
        });
        secured.MapPost("/fd/schemes", async (FdScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.SaveSchemeAsync(conn, rc, null, req));
        });
        secured.MapPut("/fd/schemes/{code}", async (string code, FdScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.SaveSchemeAsync(conn, rc, code.ToUpperInvariant(), req));
        });
        secured.MapPost("/fd/quote", async (FdQuoteInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.QuoteAsync(conn, rc, req));
        });
        secured.MapPost("/fd", async (FdOpenInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.OpenAsync(conn, rc, req));
        });
        secured.MapGet("/fd", async (string? view, string? q, long? memberId, DateOnly? from, DateOnly? to, string? scheme, string? mode,
            long? openedBy, int? days, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.ListAsync(conn, rc, new FdListQuery(view, q, memberId, from, to, scheme, mode, openedBy, days)));
        });
        secured.MapGet("/fd/payouts/log", async (DateOnly? from, DateOnly? to, string? kind, string? q, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.PayoutLogAsync(conn, rc, from, to, kind, q));
        });
        secured.MapGet("/fd/payouts/due", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.PayoutsDueAsync(conn, rc));
        });
        secured.MapPost("/fd/payouts/run", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.RunPayoutsAsync(conn, rc));
        });
        secured.MapGet("/fd/{accountNo}", async (string accountNo, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.GetAsync(conn, rc, accountNo));
        });
        secured.MapGet("/fd/{accountNo}/closure", async (string accountNo, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.ClosureQuoteAsync(conn, rc, accountNo));
        });
        secured.MapPost("/fd/{accountNo}/close", async (string accountNo, FdCloseInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FdService.CloseAsync(conn, rc, accountNo, req));
        });

        // ---------------- Opening balances ----------------
        secured.MapGet("/opening", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await OpeningBalances.GetAsync(conn, rc));
        });
        secured.MapPut("/opening", async (OpeningDraftInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await OpeningBalances.SaveDraftAsync(conn, rc, req));
        });
        secured.MapPost("/opening/members", async (ImportInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await OpeningBalances.ImportMembersAsync(conn, rc, req));
        });
        secured.MapDelete("/opening/members", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await OpeningBalances.ClearImportAsync(conn, rc));
        });
        secured.MapPost("/opening/post", async (PostOpeningInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await OpeningBalances.PostAsync(conn, rc, req));
        });

        // ---------------- Manual vouchers and account heads ----------------
        // ---------------- Gold loans ----------------
        secured.MapGet("/gold/schemes", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            rc.Require("member.view");
            return Results.Ok(await GoldLoanService.SchemesAsync(conn));
        });
        secured.MapPost("/gold/schemes", async (GoldScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.SaveSchemeAsync(conn, rc, null, req));
        });
        secured.MapPut("/gold/schemes/{code}", async (string code, GoldScheme req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.SaveSchemeAsync(conn, rc, code.ToUpperInvariant(), req));
        });
        secured.MapGet("/gold/rates", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.RatesAsync(conn, rc));
        });
        secured.MapPost("/gold/rates", async (GoldRateInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.SetRateAsync(conn, rc, req));
        });
        secured.MapPost("/gold/quote", async (GoldQuoteInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.QuoteAsync(conn, rc, req));
        });
        secured.MapPost("/gold", async (GoldOpenInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.OpenAsync(conn, rc, req));
        });
        secured.MapGet("/gold", async (string? view, string? q, long? memberId, DateOnly? from, DateOnly? to, string? scheme, int? days, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.ListAsync(conn, rc, new GoldListQuery(view, q, memberId, from, to, scheme, days)));
        });
        secured.MapGet("/gold/{id:long}", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.GetAsync(conn, rc, id));
        });
        secured.MapPost("/gold/{id:long}/pay", async (long id, GoldPayInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.PayAsync(conn, rc, id, req));
        });
        secured.MapGet("/gold/next-packet", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.NextPacketAsync(conn, rc));
        });
        secured.MapPost("/gold/{id:long}/photos", async (long id, GoldPhotoInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.AddPhotoAsync(conn, rc, id, req));
        });
        secured.MapGet("/gold/{id:long}/photos/{seq:int}", async (long id, int seq, ApiContext ctx, HttpResponse response) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            var (content, contentType) = await GoldLoanService.PhotoAsync(conn, rc, id, seq);
            response.Headers.CacheControl = "private, no-store";
            return Results.File(content, contentType);
        });
        secured.MapPost("/gold/{id:long}/close", async (long id, GoldCloseInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await GoldLoanService.CloseAsync(conn, rc, id, req));
        });

        secured.MapGet("/vouchers/options", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await ManualVouchers.OptionsAsync(conn, rc));
        });
        secured.MapPost("/vouchers", async (ManualVoucherInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await ManualVouchers.SubmitAsync(conn, rc, req));
        });
        secured.MapGet("/vouchers/{id:long}", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountHeads.VoucherAsync(conn, rc, id));
        });
        secured.MapGet("/heads", async (bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountHeads.ListAsync(conn, rc, allBranches ?? false));
        });
        secured.MapPost("/heads", async (NewHead req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountHeads.AddAsync(conn, rc, req));
        });
        secured.MapPut("/heads/{code}", async (string code, HeadUpdate req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountHeads.UpdateAsync(conn, rc, code, req));
        });
        secured.MapGet("/heads/{code}/ledger", async (string code, DateOnly? from, DateOnly? to, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountHeads.LedgerAsync(conn, rc, code, from, to, allBranches ?? false));
        });

        secured.MapGet("/vouchers/{id:long}/receipt", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await ReceiptService.GetAsync(conn, rc, id));
        });

        secured.MapPost("/vouchers/{id:long}/printed", async (long id, PrintedRequest req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(new { printCount = await ReceiptService.MarkPrintedAsync(conn, rc, id, req.Copies ?? "SINGLE") });
        });

        secured.MapPost("/vouchers/{id:long}/reverse", async (long id, ReasonRequest req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AccountService.ReverseAsync(conn, rc, id, req.Reason));
        });

        // ---------------- Reports ----------------
        secured.MapGet("/dashboard", async (DateOnly? date, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await DashboardService.GetAsync(conn, rc, date, allBranches ?? false));
        });

        secured.MapGet("/audit", async (DateOnly? from, DateOnly? to, string? category, long? userId, long? memberId, string? q,
            bool? allBranches, string? log, int? page, int? pageSize, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AuditService.ListAsync(conn, rc,
                new AuditFilter(from, to, category, userId, memberId, q, allBranches ?? false, log), page ?? 1, pageSize ?? 50));
        });

        secured.MapGet("/audit/accounts", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AuditService.AccountsAsync(conn, rc));
        });

        secured.MapGet("/audit/export", async (DateOnly? from, DateOnly? to, string? category, long? userId, long? memberId, string? q,
            bool? allBranches, string? log, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            var filter = new AuditFilter(from, to, category, userId, memberId, q, allBranches ?? false, log);
            var csv = await AuditService.ExportCsvAsync(conn, rc, filter);
            var name = AuditService.IsAccessLog(filter) ? "logins" : "activity";
            return Results.File(csv, "text/csv; charset=utf-8", $"{name}-{DateTime.Now:yyyyMMdd-HHmm}.csv");
        });

        secured.MapGet("/audit/verify", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AuditService.VerifyAsync(conn, rc));
        });

        secured.MapGet("/audit/staff", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await AuditService.StaffAsync(conn, rc));
        });

        // ---------------- Users ----------------
        secured.MapGet("/users", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await UserAdmin.ListAsync(conn, rc));
        });
        secured.MapGet("/users/options", async (ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await UserAdmin.OptionsAsync(conn, rc));
        });
        secured.MapPost("/users", async (CreateUser req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await UserAdmin.CreateAsync(conn, rc, req));
        });
        secured.MapPut("/users/{id:long}", async (long id, UpdateUser req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await UserAdmin.UpdateAsync(conn, rc, id, req));
        });
        secured.MapPost("/users/{id:long}/reset-password", async (long id, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await UserAdmin.ResetPasswordAsync(conn, rc, id));
        });
        secured.MapPost("/users/{id:long}/{action:regex(^(lock|unlock|disable|enable)$)}", async (long id, string action, StatusInput? req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await UserAdmin.SetStatusAsync(conn, rc, id, action, req ?? new StatusInput(null)));
        });
        secured.MapPost("/users/{id:long}/drawers", async (long id, DrawerInput req, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await UserAdmin.OpenDrawerAsync(conn, rc, id, req));
        });

        secured.MapGet("/reports/trial-balance", async (bool? consolidated, DateOnly? asOf, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(asOf is { } d
                ? await FinancialReports.TrialBalanceAsync(conn, rc, d, consolidated ?? false)
                : await ReportService.TrialBalanceAsync(conn, rc, consolidated ?? false));
        });
        secured.MapGet("/reports/cash-book", async (DateOnly from, DateOnly to, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FinancialReports.CashBookAsync(conn, rc, from, to, allBranches ?? false));
        });
        secured.MapGet("/reports/receipts-payments", async (DateOnly from, DateOnly to, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FinancialReports.ReceiptsPaymentsAsync(conn, rc, from, to, allBranches ?? false));
        });
        secured.MapGet("/reports/profit-loss", async (DateOnly from, DateOnly to, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FinancialReports.ProfitLossAsync(conn, rc, from, to, allBranches ?? false));
        });
        secured.MapGet("/reports/accounts", async (DateOnly from, DateOnly to, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FinancialReports.AccountsAsync(conn, rc, from, to, allBranches ?? false));
        });
        secured.MapGet("/reports/cash-bank", async (DateOnly from, DateOnly to, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FinancialReports.CashBankAsync(conn, rc, from, to, allBranches ?? false));
        });
        secured.MapGet("/reports/loan-dcb", async (DateOnly from, DateOnly to, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await LoanMemberReports.DcbAsync(conn, rc, from, to, allBranches ?? false));
        });
        secured.MapGet("/members/{id:long}/statement", async (long id, DateOnly from, DateOnly to, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await LoanMemberReports.MemberStatementAsync(conn, rc, id, from, to));
        });
        secured.MapGet("/reports/balance-sheet", async (DateOnly asOf, bool? allBranches, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await FinancialReports.BalanceSheetAsync(conn, rc, asOf, allBranches ?? false));
        });

        secured.MapGet("/reports/day-book", async (DateOnly date, ApiContext ctx) =>
        {
            var (conn, rc) = await ctx.ForBranchAsync();
            return Results.Ok(await ReportService.DayBookAsync(conn, rc, date));
        });
    }
}
