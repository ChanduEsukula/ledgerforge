using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Banking.Api.Controllers;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Auth;
using Banking.Application.Demo;
using Banking.Infrastructure.Demo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Banking.Api.Demo;

// Runs before automatic model-state rejection so invalid financial attempts count too.
public sealed class DemoSessionFilter(
    IDemoSessionService sessions,
    IOptions<DemoSessionOptions> options,
    IClock clock) : IAsyncActionFilter, IOrderedFilter
{
    public int Order => -3000;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var action = (ControllerActionDescriptor)context.ActionDescriptor;
        if (action.ControllerTypeInfo.AsType() == typeof(DemoSessionsController)
            && action.ActionName == nameof(DemoSessionsController.Create))
        {
            if (!options.Value.Enabled)
            {
                Reject(context, 404, "Not found");
                return;
            }

            await next();
            return;
        }

        var user = context.HttpContext.User;
        var authenticated = user.Identity?.IsAuthenticated == true;
        if (authenticated && (user.IsInRole(UserRoles.Admin) || user.HasClaim("role", UserRoles.Admin)))
        {
            await next();
            return;
        }

        var isDemoScenario = (action.ControllerName, action.ActionName) is
            ("Planning", "LoadDemoScenario")
            or ("Risk", "SimulateCardTransaction");
        var subject = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var session = authenticated && Guid.TryParse(subject, out var userId)
            ? await sessions.GetAsync(userId, context.HttpContext.RequestAborted)
            : null;
        var demoClaim = user.FindFirst("demo_session")?.Value;
        if ((demoClaim is not null || session is not null) && (session is null || demoClaim != subject))
        {
            Reject(context, 401, "Invalid demo session");
            return;
        }

        if (session is null)
        {
            var isAllowedAdminAuthRoute = !authenticated
                && options.Value.Enabled
                && options.Value.AllowAdminLogin
                && action.ControllerTypeInfo.AsType() == typeof(AuthController)
                && action.ActionName is nameof(AuthController.Login) or nameof(AuthController.Refresh);

            if (isAllowedAdminAuthRoute)
            {
                await next();
                return;
            }

            if (options.Value.Enabled || isDemoScenario)
            {
                Reject(context, authenticated ? 403 : 401, "An active demo session is required");
                return;
            }

            await next();
            return;
        }

        // Apply restrictions to demo identities even if demo mode is later disabled.
        if (session.ExpiresAt <= clock.UtcNow)
        {
            Reject(context, 401, "Demo session expired");
            return;
        }

        var financialWrite = (action.ControllerName, action.ActionName) is
            ("Deposits", "Deposit") or ("Transfers", "Transfer");
        var consumesWriteBudget = financialWrite || isDemoScenario;
        var allowedRead = (action.ControllerName, action.ActionName) is
            ("Accounts", "GetAccounts") or ("Accounts", "GetById")
            or ("Statement", "GetStatement") or ("Transfers", "GetById")
            or ("Ledger", "GetAccountEntries") or ("Ledger", "GetJournalEntryById")
            or ("Assistant", "SendMessage")
            or ("Planning", "GetSpendingSummary")
            or ("Planning", "UpsertBudget")
            or ("Planning", "AssignTransactionCategory")
            or ("Risk", "EvaluateFeatures")
            or ("Risk", "ReconcileSimulatedCardTransaction")
            or ("Risk", "GetMyAssessments")
            or ("Risk", "GetAssessmentByOperationId")
            or ("Risk", "ExplainAssessment")
            or ("MlProxy", "GetEvaluationArtifacts")
            or ("MlProxy", "PredictFraud")
            or ("MlProxy", "PredictAnomaly");
        if (!consumesWriteBudget && !allowedRead)
        {
            Reject(context, 403, "Endpoint unavailable to demo sessions");
            return;
        }

        if (consumesWriteBudget)
        {
            var id = Guid.Parse(subject!);
            if (!await sessions.TryConsumeWriteAsync(id, context.HttpContext.RequestAborted))
            {
                Reject(context, session.ExpiresAt <= clock.UtcNow ? 401 : 429, "Demo write budget exhausted or session expired");
                return;
            }
        }

        if (financialWrite)
        {
            context.ActionArguments.TryGetValue("request", out var request);
            var amount = request switch
            {
                DepositRequest deposit => deposit.Amount,
                TransferRequest transfer => transfer.Amount,
                _ => 0m
            };
            if (amount > 100m)
            {
                Reject(context, 400, "Demo operations cannot exceed 100 demo units");
                return;
            }

            var belongs = request switch
            {
                DepositRequest deposit => Owns(session, deposit.AccountId),
                TransferRequest transfer => Owns(session, transfer.SourceAccountId) && Owns(session, transfer.DestinationAccountId),
                _ => true // Existing model validation rejects unbound/invalid requests.
            };
            if (!belongs)
            {
                Reject(context, 403, "Accounts must belong to this demo session");
                return;
            }
        }

        await next();
    }

    private static bool Owns(DemoSessionAccess session, Guid accountId)
        => accountId == session.CheckingAccountId || accountId == session.SavingsAccountId;

    private static void Reject(ActionExecutingContext context, int status, string title)
    {
        context.Result = new ObjectResult(new ProblemDetails { Status = status, Title = title }) { StatusCode = status };
    }
}
