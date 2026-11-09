using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Banking.Application.Abstractions.Clock;
using Banking.Application.Accounts;
using Banking.Application.Assistant;
using Banking.Application.Auth;
using Banking.Application.Exceptions;
using Banking.Application.Observability;
using Banking.Application.Planning;
using Banking.Application.Risk;
using Banking.Application.Transfers;
using Banking.Infrastructure.Assistant;
using Banking.Infrastructure.Auth;
using Banking.Infrastructure.Persistence;
using Banking.Infrastructure.Planning;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Banking.Infrastructure.Risk;

public sealed class PaymentRiskAssessmentService(
    BankingDbContext db,
    ICardSimModelEvaluator evaluator,
    IAccountService accounts,
    ITransferService transfers,
    ICustomerMoneyEvidenceReader evidenceReader,
    IClock clock,
    ILogger<PaymentRiskAssessmentService> logger,
    ICustomerMoneyAssistant? moneyAssistant = null,
    OperationContext? operationContext = null) : IPaymentRiskAssessmentService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly string[] DefaultFailOpenLimitations =
    [
        "Advisory ML risk evaluation failed open; the underlying financial transfer and double-entry ledger postings completed normally.",
        "Risk scores are advisory probabilities for educational investigation only and never block or mutate ledger postings."
    ];

    public CardSimModelEvaluationResult EvaluateAdvisoryFeatures(CardSimTransactionFeatures features)
        => evaluator.Evaluate(features);

    public async Task<SimulatedCardTransactionResponse> SimulateCardTransactionAsync(
        SimulateCardTransactionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.RequesterUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(command));
        }

        if (string.IsNullOrWhiteSpace(command.IdempotencyKey) || command.IdempotencyKey.Length > 256)
        {
            throw new ArgumentException("Idempotency-Key header must contain between 1 and 256 characters.", nameof(command));
        }

        var features = new CardSimTransactionFeatures(
            command.Amount,
            command.CreditCard,
            command.Remote,
            command.Hour,
            command.Distance);

        CardSimJsonModelEvaluator.ValidateFeatures(features);

        var demoSession = await db.DemoSessions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == command.RequesterUserId, cancellationToken);
        var checkingAccount = demoSession is null
            ? null
            : await db.AccountsReadModel.AsNoTracking()
                .SingleOrDefaultAsync(
                    a => a.Id == demoSession.CheckingAccountId && a.OwnerUserId == command.RequesterUserId,
                    cancellationToken);
        var savingsAccount = demoSession is null
            ? null
            : await db.AccountsReadModel.AsNoTracking()
                .SingleOrDefaultAsync(
                    a => a.Id == demoSession.SavingsAccountId && a.OwnerUserId == command.RequesterUserId,
                    cancellationToken);

        CustomerSpendingPlanningService.ValidateScenarioDemoSessionAndAccounts(
            demoSession,
            clock.UtcNow,
            command.RequesterUserId,
            checkingAccount,
            savingsAccount);

        var counterpartyAccountId = await EnsurePrivateFictionalCounterpartyAccountAsync(
            command.RequesterUserId,
            cancellationToken);

        var descriptor = BuildSimulatedCardDescription(command.MerchantDescriptor, features);

        var transfer = await transfers.TransferAsync(
            new TransferMoneyCommand(
                checkingAccount!.Id,
                counterpartyAccountId,
                features.Amount,
                descriptor,
                command.IdempotencyKey.Trim(),
                command.RequesterUserId,
                command.RequesterRole),
            cancellationToken);

        operationContext?.SetOperation(transfer.TransferId);

        var existingAssessment = await db.PaymentRiskAssessments
            .SingleOrDefaultAsync(r => r.OperationId == transfer.TransferId, cancellationToken);

        if (existingAssessment is not null && existingAssessment.Status == "evaluated")
        {
            return new SimulatedCardTransactionResponse(transfer, ToDto(existingAssessment));
        }

        var nowUtc = clock.UtcNow;
        PaymentRiskAssessmentRecord record;

        try
        {
            var eval = evaluator.Evaluate(features);
            record = existingAssessment ?? new PaymentRiskAssessmentRecord
            {
                Id = Guid.NewGuid(),
                OperationId = transfer.TransferId,
                OwnerUserId = command.RequesterUserId,
                SourceAccountId = transfer.SourceAccountId,
                DestinationAccountId = transfer.DestinationAccountId,
                Amount = transfer.Amount,
                Description = transfer.Description
            };

            record.Status = "evaluated";
            record.ModelName = eval.ModelName;
            record.ModelVersion = eval.ModelVersion;
            record.FeatureSchemaVersion = eval.FeatureSchemaVersion;
            record.RiskScore = eval.RiskScore;
            record.RawLogOdds = eval.RawLogOdds;
            record.RiskCategory = eval.RiskCategory;
            record.AdvisoryDecision = eval.AdvisoryDecision;
            record.ElevatedThreshold = eval.ElevatedThreshold;
            record.ReviewThreshold = eval.ReviewThreshold;
            record.FeaturesJson = JsonSerializer.Serialize(eval.Features, Json);
            record.FeatureContributionsJson = JsonSerializer.Serialize(eval.FeatureContributions, Json);
            record.ExplanationSummary = eval.ExplanationSummary;
            record.LimitationsJson = JsonSerializer.Serialize(eval.Limitations, Json);
            record.EvaluatedAt = nowUtc;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "CardSim advisory risk inference failed open for operation {OperationId}. Financial transfer succeeded.",
                transfer.TransferId);

            record = existingAssessment ?? new PaymentRiskAssessmentRecord
            {
                Id = Guid.NewGuid(),
                OperationId = transfer.TransferId,
                OwnerUserId = command.RequesterUserId,
                SourceAccountId = transfer.SourceAccountId,
                DestinationAccountId = transfer.DestinationAccountId,
                Amount = transfer.Amount,
                Description = transfer.Description
            };

            record.Status = "failed_open";
            record.ModelName = "hist_gradient_boosting";
            record.ModelVersion = "cardsim-hgb-baseline-sigmoid-v1";
            record.FeatureSchemaVersion = "cardsim-baseline-5f-v1";
            record.RiskScore = null;
            record.RawLogOdds = null;
            record.RiskCategory = "Unavailable";
            record.AdvisoryDecision = "UnavailableFailOpen";
            record.ElevatedThreshold = 0.15;
            record.ReviewThreshold = 0.46;
            record.FeaturesJson = JsonSerializer.Serialize(features, Json);
            record.FeatureContributionsJson = "[]";
            record.ExplanationSummary = "Advisory ML risk inference was unavailable (fail-open); the underlying financial transfer and double-entry ledger postings completed normally.";
            record.LimitationsJson = JsonSerializer.Serialize(DefaultFailOpenLimitations, Json);
            record.EvaluatedAt = nowUtc;
        }

        if (existingAssessment is null)
        {
            db.PaymentRiskAssessments.Add(record);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            db.ChangeTracker.Clear();
            var raced = await db.PaymentRiskAssessments.AsNoTracking()
                .SingleOrDefaultAsync(r => r.OperationId == transfer.TransferId, cancellationToken);
            if (raced is not null)
            {
                return new SimulatedCardTransactionResponse(transfer, ToDto(raced));
            }

            logger.LogWarning(
                ex,
                "Payment risk assessment persistence failed open after committed transfer {OperationId}. Returning fail-open advisory status.",
                transfer.TransferId);

            return new SimulatedCardTransactionResponse(
                transfer,
                BuildUnavailableFailOpenDto(
                    command.RequesterUserId,
                    transfer,
                    features,
                    nowUtc,
                    "Advisory risk assessment record could not be persisted after the transfer committed; the underlying financial transfer and double-entry ledger postings completed normally.",
                    modelName: "hist_gradient_boosting",
                    modelVersion: "cardsim-hgb-baseline-sigmoid-v1",
                    featureSchemaVersion: "cardsim-baseline-5f-v1"));
        }

        return new SimulatedCardTransactionResponse(transfer, ToDto(record));
    }

    public async Task<SimulatedCardTransactionResponse> ReconcileSimulatedCardTransactionAsync(
        Guid customerUserId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 256)
        {
            throw new ArgumentException("Idempotency-Key header must contain between 1 and 256 characters.", nameof(idempotencyKey));
        }

        var normalizedKey = idempotencyKey.Trim();
        var idempotencyRecord = await db.IdempotencyRecords.AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.UserId == customerUserId
                    && r.OperationType == "Transfer"
                    && r.IdempotencyKey == normalizedKey,
                cancellationToken)
            ?? throw new NotFoundException("No committed simulated card transaction was found for this Idempotency-Key.");

        var transfer = JsonSerializer.Deserialize<TransferResponse>(idempotencyRecord.ResponsePayload, Json)
            ?? throw new InvalidOperationException("Stored idempotency transfer response could not be deserialized.");

        operationContext?.SetOperation(transfer.TransferId);

        var assessmentRecord = await db.PaymentRiskAssessments.AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.OperationId == transfer.TransferId && r.OwnerUserId == customerUserId,
                cancellationToken);

        var assessmentDto = assessmentRecord is not null
            ? ToDto(assessmentRecord)
            : BuildUnavailableFailOpenDto(
                customerUserId,
                transfer,
                features: null,
                evaluatedAt: null,
                explanationSummary: "Advisory risk assessment record was not found for this committed transfer; payment completion is confirmed by the idempotency and ledger records (fail-open).",
                modelName: "Unavailable",
                modelVersion: "Unavailable",
                featureSchemaVersion: "Unavailable");

        return new SimulatedCardTransactionResponse(transfer, assessmentDto);
    }

    public async Task<PaymentRiskAssessmentDto> GetAssessmentByOperationIdAsync(
        Guid requesterUserId,
        string requesterRole,
        Guid operationId,
        CancellationToken cancellationToken = default)
    {
        var record = await db.PaymentRiskAssessments.AsNoTracking()
            .SingleOrDefaultAsync(r => r.OperationId == operationId, cancellationToken)
            ?? throw new NotFoundException("Payment risk assessment was not found for this operation.");

        if (requesterRole != UserRoles.Admin && record.OwnerUserId != requesterUserId)
        {
            throw new ForbiddenException("Customers can access only their own payment risk assessments.");
        }

        return ToDto(record);
    }

    public async Task<IReadOnlyList<PaymentRiskAssessmentDto>> GetCustomerAssessmentsAsync(
        Guid customerUserId,
        CancellationToken cancellationToken = default)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        var records = await db.PaymentRiskAssessments.AsNoTracking()
            .Where(r => r.OwnerUserId == customerUserId)
            .OrderByDescending(r => r.EvaluatedAt)
            .ThenByDescending(r => r.Id)
            .Take(25)
            .ToListAsync(cancellationToken);

        return records.Select(ToDto).ToArray();
    }

    public async Task<AssistantMessageResponse> ExplainAssessmentEvidenceAsync(
        Guid customerUserId,
        Guid operationId,
        string? question,
        CancellationToken cancellationToken = default)
    {
        if (customerUserId == Guid.Empty)
        {
            throw new ArgumentException("Authenticated customer ID is required.", nameof(customerUserId));
        }

        if (operationId == Guid.Empty)
        {
            throw new ArgumentException("Operation ID is required.", nameof(operationId));
        }

        // Verify ownership and existence first; if the risk assessment record is missing for a committed owned transfer, synthesize fail-open metadata.
        PaymentRiskAssessmentDto assessment;
        try
        {
            assessment = await GetAssessmentByOperationIdAsync(
                customerUserId,
                UserRoles.Customer,
                operationId,
                cancellationToken);
        }
        catch (NotFoundException)
        {
            var transferRow = await db.TransfersReadModel.AsNoTracking()
                .SingleOrDefaultAsync(t => t.Id == operationId && t.OwnerUserId == customerUserId, cancellationToken)
                ?? throw new NotFoundException("Payment risk assessment was not found for this operation.");

            assessment = BuildUnavailableFailOpenDto(
                customerUserId,
                new TransferResponse(
                    transferRow.Id,
                    transferRow.SourceAccountId,
                    transferRow.DestinationAccountId,
                    transferRow.Amount,
                    transferRow.Status,
                    transferRow.Description,
                    transferRow.OccurredOn),
                features: null,
                evaluatedAt: null,
                explanationSummary: "Advisory risk assessment record was not found for this committed transfer; payment completion is confirmed by the double-entry ledger (fail-open).",
                modelName: "Unavailable",
                modelVersion: "Unavailable",
                featureSchemaVersion: "Unavailable");
        }

        var effectiveQuestion = string.IsNullOrWhiteSpace(question)
            ? $"Why did simulated card transaction {operationId:D} receive its advisory fraud-risk assessment?"
            : $"{question.Trim()} (transactionRef: {operationId:D})";

        if (moneyAssistant is not null)
        {
            try
            {
                var llmResponse = await moneyAssistant.RespondAsync(
                    customerUserId,
                    effectiveQuestion.Length <= 1000 ? effectiveQuestion : effectiveQuestion[..1000],
                    null,
                    cancellationToken);

                var opRef = operationId.ToString("D");
                if (llmResponse.EvidenceCards.Any(c =>
                        c.Kind == "risk_assessment"
                        && string.Equals(c.TransactionRef, opRef, StringComparison.OrdinalIgnoreCase)))
                {
                    return llmResponse;
                }
            }
            catch (MoneyAssistantUnavailableException)
            {
                // Fall back to deterministic evidence-grounded explanation using the same read-only tool
            }
        }

        var args = JsonSerializer.SerializeToElement(new { transactionRef = operationId.ToString("D") }, Json);
        var observation = await evidenceReader.ExecuteToolAsync(
            customerUserId,
            "E1",
            MoneyAssistantTools.ExplainMyTransaction,
            args,
            cancellationToken);

        var hasJournal = observation.Facts.TryGetProperty("hasDoubleEntryJournal", out var journalProp)
            && journalProp.ValueKind == JsonValueKind.True;

        var topDrivers = assessment.FeatureContributions
            .Where(c => c.Direction == "increases_risk")
            .Take(3)
            .Select(c => $"{c.Feature}={c.Value.ToString("0.##", CultureInfo.InvariantCulture)} (Δ+{c.ScoreDelta.ToString("0.0000", CultureInfo.InvariantCulture)} vs baseline {c.ReferenceValue.ToString("0.##", CultureInfo.InvariantCulture)})")
            .ToArray();

        var findings = new List<AssistantFinding>
        {
            new(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Transaction {operationId:D} is a committed {assessment.Amount:0.00} USD debit from your checking account with verified double-entry journal status: {(hasJournal ? "balanced journal recorded" : "statement entry recorded")}."),
                ["E1"]),
            new(
                assessment.Status == "evaluated" && assessment.RiskScore.HasValue
                    ? string.Create(
                        CultureInfo.InvariantCulture,
                        $"Model {assessment.ModelVersion} ({assessment.ModelName}, schema {assessment.FeatureSchemaVersion}) assigned a calibrated risk score of {assessment.RiskScore.Value:0.0000} ({assessment.RiskCategory} risk, advisory decision: {assessment.AdvisoryDecision}; thresholds elevated>={assessment.ElevatedThreshold:0.00}, review>={assessment.ReviewThreshold:0.00}).")
                    : $"Advisory risk evaluation status for {operationId:D} is '{assessment.Status}' ({assessment.AdvisoryDecision}); the financial transfer completed safely via fail-open design.",
                ["E1"]),
            new(
                topDrivers.Length > 0
                    ? $"Counterfactual feature attribution shows the primary upward risk drivers were: {string.Join(", ", topDrivers)}."
                    : assessment.Features is not null
                        ? string.Create(
                            CultureInfo.InvariantCulture,
                            $"All 5 evaluated pre-authorization features (amount={assessment.Features.Amount:0.00} USD, creditCard={assessment.Features.CreditCard}, remote={assessment.Features.Remote}, hour={assessment.Features.Hour}, distance={assessment.Features.Distance:0.0}) remained near or below the non-fraud training baseline.")
                        : "Pre-authorization card scenario details are unavailable because no advisory risk assessment record exists for this operation.",
                ["E1"])
        };

        var reply = assessment.Status == "evaluated" && assessment.RiskScore.HasValue
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"Simulated card transaction {operationId:D} ({assessment.Amount:0.00} USD) received a {assessment.RiskCategory} advisory risk assessment (calibrated score {assessment.RiskScore.Value:0.0000}, decision: {assessment.AdvisoryDecision}) from model {assessment.ModelVersion}. {assessment.ExplanationSummary}")
            : $"Simulated card transaction {operationId:D} ({assessment.Amount:0.00} USD) completed in the ledger, while the advisory ML risk evaluation recorded status '{assessment.Status}' ({assessment.AdvisoryDecision}).";

        return new AssistantMessageResponse(
            Guid.NewGuid(),
            "completed",
            reply,
            findings,
            assessment.Limitations,
            observation.Cards,
            0,
            1);
    }

    private static string BuildSimulatedCardDescription(string? merchantDescriptor, CardSimTransactionFeatures features)
    {
        var channel = features.Remote == 1 ? "CNP-Remote" : "POS-InPerson";
        var card = features.CreditCard == 1 ? "Credit" : "Debit";
        var cleanMerchant = CustomerMoneyEvidenceReader.MinimizeUntrustedCustomerNote(merchantDescriptor);
        if (string.IsNullOrWhiteSpace(cleanMerchant))
        {
            cleanMerchant = "Simulated Card Merchant";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Simulated card purchase ({channel}/{card}, {features.Hour:00}:00 UTC) - {cleanMerchant}");
    }

    private async Task<Guid> EnsurePrivateFictionalCounterpartyAccountAsync(
        Guid customerUserId,
        CancellationToken cancellationToken)
    {
        var email = $"fictional-counterparty-{customerUserId:N}@ledgerforge.invalid";
        var existingUser = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.NormalizedEmail == email, cancellationToken);

        Guid counterpartyUserId;
        if (existingUser is null)
        {
            counterpartyUserId = Guid.NewGuid();
            db.Users.Add(new UserRecord
            {
                Id = counterpartyUserId,
                Email = email,
                NormalizedEmail = email,
                PasswordHash = $"disabled-fictional-counterparty:{Convert.ToHexString(RandomNumberGenerator.GetBytes(32))}",
                Role = UserRoles.Customer,
                CreatedAt = clock.UtcNow
            });

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                var racedUser = await db.Users.AsNoTracking()
                    .SingleAsync(u => u.NormalizedEmail == email, cancellationToken);
                counterpartyUserId = racedUser.Id;
            }
        }
        else
        {
            counterpartyUserId = existingUser.Id;
        }

        var existingAccount = await db.AccountsReadModel.AsNoTracking()
            .Where(a => a.OwnerUserId == counterpartyUserId)
            .OrderBy(a => a.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingAccount is not null)
        {
            return existingAccount.Id;
        }

        var opened = await accounts.OpenAsync(
            new OpenAccountCommand(counterpartyUserId, UserRoles.Customer),
            cancellationToken);
        return opened.AccountId;
    }

    internal static PaymentRiskAssessmentDto BuildUnavailableFailOpenDto(
        Guid ownerUserId,
        TransferResponse transfer,
        CardSimTransactionFeatures? features = null,
        DateTimeOffset? evaluatedAt = null,
        string explanationSummary = "Advisory risk assessment record was not found for this committed transfer; payment completion is confirmed by the double-entry ledger (fail-open).",
        string modelName = "Unavailable",
        string modelVersion = "Unavailable",
        string featureSchemaVersion = "Unavailable")
    {
        return new PaymentRiskAssessmentDto(
            Guid.Empty,
            transfer.TransferId,
            ownerUserId,
            transfer.SourceAccountId,
            transfer.DestinationAccountId,
            transfer.Amount,
            transfer.Description,
            "failed_open",
            modelName,
            modelVersion,
            featureSchemaVersion,
            null,
            null,
            "Unavailable",
            "UnavailableFailOpen",
            0.15,
            0.46,
            features,
            [],
            explanationSummary,
            DefaultFailOpenLimitations,
            evaluatedAt);
    }

    internal static PaymentRiskAssessmentDto ToDto(PaymentRiskAssessmentRecord record)
    {
        var features = DeserializeOrDefault<CardSimTransactionFeatures?>(
            record.FeaturesJson,
            null);
        if (features is not null && features.Amount <= 0)
        {
            features = null;
        }
        var contributions = DeserializeOrDefault<IReadOnlyList<RiskFeatureContributionDto>>(
            record.FeatureContributionsJson,
            []);
        var limitations = DeserializeOrDefault<IReadOnlyList<string>>(
            record.LimitationsJson,
            DefaultFailOpenLimitations);

        return new PaymentRiskAssessmentDto(
            record.Id,
            record.OperationId,
            record.OwnerUserId,
            record.SourceAccountId,
            record.DestinationAccountId,
            record.Amount,
            record.Description,
            record.Status,
            record.ModelName,
            record.ModelVersion,
            record.FeatureSchemaVersion,
            record.RiskScore,
            record.RawLogOdds,
            record.RiskCategory,
            record.AdvisoryDecision,
            record.ElevatedThreshold,
            record.ReviewThreshold,
            features,
            contributions,
            record.ExplanationSummary,
            limitations,
            record.EvaluatedAt);
    }

    private static T DeserializeOrDefault<T>(string? json, T fallback)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, Json) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }
}
