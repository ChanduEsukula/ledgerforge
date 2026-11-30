using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Banking.Application.Risk;

namespace Banking.Infrastructure.Risk;

/// <summary>
/// In-process CPU evaluator for the exported CardSim HistGradientBoosting + Platt Sigmoid
/// calibrated model artifact (<c>cardsim-hgb-baseline-sigmoid-v1</c>).
/// Produces bit-exact probability parity with scikit-learn's CalibratedClassifierCV
/// and computes single-feature counterfactual attributions against the non-fraud training median baseline.
/// </summary>
public sealed class CardSimJsonModelEvaluator : ICardSimModelEvaluator
{
    private const string EmbeddedResourceName = "Banking.Infrastructure.Risk.Models.cardsim_hgb_baseline_sigmoid_v1.json";

    private static readonly Lazy<PortableCardSimModelSpec> DefaultSpec = new(LoadEmbeddedSpec);

    private readonly PortableCardSimModelSpec _spec;
    private readonly double[] _referenceVector;

    public CardSimJsonModelEvaluator()
        : this(DefaultSpec.Value)
    {
    }

    internal CardSimJsonModelEvaluator(PortableCardSimModelSpec spec)
    {
        _spec = spec ?? throw new ArgumentNullException(nameof(spec));
        if (_spec.FeatureNames is not { Count: 5 }
            || _spec.FeatureNames[0] != "amount"
            || _spec.FeatureNames[1] != "credit_card"
            || _spec.FeatureNames[2] != "remote"
            || _spec.FeatureNames[3] != "hour"
            || _spec.FeatureNames[4] != "distance")
        {
            throw new InvalidOperationException("CardSim model spec feature_names must match ['amount', 'credit_card', 'remote', 'hour', 'distance'].");
        }

        _referenceVector =
        [
            _spec.ReferenceBaseline.GetValueOrDefault("amount", 12.4),
            _spec.ReferenceBaseline.GetValueOrDefault("credit_card", 0.0),
            _spec.ReferenceBaseline.GetValueOrDefault("remote", 0.0),
            _spec.ReferenceBaseline.GetValueOrDefault("hour", 12.0),
            _spec.ReferenceBaseline.GetValueOrDefault("distance", 84.8764)
        ];
    }

    public static CardSimJsonModelEvaluator FromJson(string json)
    {
        var spec = JsonSerializer.Deserialize<PortableCardSimModelSpec>(json)
            ?? throw new InvalidOperationException("Failed to deserialize CardSim portable model spec.");
        return new CardSimJsonModelEvaluator(spec);
    }

    public CardSimModelEvaluationResult Evaluate(CardSimTransactionFeatures features)
    {
        ArgumentNullException.ThrowIfNull(features);
        ValidateFeatures(features);

        double[] x =
        [
            (double)features.Amount,
            features.CreditCard,
            features.Remote,
            features.Hour,
            features.Distance
        ];

        var (rawLogOdds, riskScore) = EvaluateRawAndProbability(x);
        var (category, decision) = ClassifyAdvisoryRisk(
            riskScore,
            _spec.ElevatedThreshold,
            _spec.ReviewThreshold);

        var contributions = new List<RiskFeatureContributionDto>(_spec.FeatureNames.Count);
        for (var i = 0; i < _spec.FeatureNames.Count; i++)
        {
            var featureName = _spec.FeatureNames[i];
            var refVal = _referenceVector[i];
            var counterfactual = (double[])x.Clone();
            counterfactual[i] = refVal;

            var (_, cfProb) = EvaluateRawAndProbability(counterfactual);
            var delta = riskScore - cfProb;
            var direction = Math.Abs(delta) < 1e-6
                ? "neutral"
                : delta > 0
                    ? "increases_risk"
                    : "decreases_risk";

            contributions.Add(new RiskFeatureContributionDto(
                featureName,
                Math.Round(x[i], 4),
                Math.Round(refVal, 4),
                Math.Round(delta, 6),
                direction));
        }

        var orderedContributions = contributions
            .OrderByDescending(c => Math.Abs(c.ScoreDelta))
            .ToArray();

        var roundedScore = Math.Round(riskScore, 6);
        var roundedLogOdds = Math.Round(rawLogOdds, 6);
        var summary = BuildExplanationSummary(
            features,
            roundedScore,
            category,
            decision,
            _spec.ElevatedThreshold,
            _spec.ReviewThreshold,
            orderedContributions);

        return new CardSimModelEvaluationResult(
            _spec.ModelName,
            _spec.ModelVersion,
            _spec.FeatureSchemaVersion,
            roundedScore,
            roundedLogOdds,
            category,
            decision,
            _spec.ElevatedThreshold,
            _spec.ReviewThreshold,
            features,
            orderedContributions,
            summary,
            _spec.Limitations);
    }

    public static void ValidateFeatures(CardSimTransactionFeatures features)
    {
        if (features.Amount <= 0m || features.Amount > 100_000m)
        {
            throw new ArgumentException("Simulated card transaction amount must be between 0.01 and 100,000.00 USD.", nameof(features));
        }

        if (features.CreditCard is not (0 or 1))
        {
            throw new ArgumentException("Feature 'creditCard' must be 0 (Debit) or 1 (Credit).", nameof(features));
        }

        if (features.Remote is not (0 or 1))
        {
            throw new ArgumentException("Feature 'remote' must be 0 (In-Person POS) or 1 (Card-Not-Present / Remote).", nameof(features));
        }

        if (features.Hour is < 0 or > 23)
        {
            throw new ArgumentException("Feature 'hour' must be an integer UTC hour between 0 and 23.", nameof(features));
        }

        if (double.IsNaN(features.Distance) || double.IsInfinity(features.Distance) || features.Distance < 0.0 || features.Distance > 10_000.0)
        {
            throw new ArgumentException("Feature 'distance' must be a finite non-negative number between 0 and 10,000.", nameof(features));
        }
    }

    private (double RawLogOdds, double Probability) EvaluateRawAndProbability(ReadOnlySpan<double> x)
    {
        var raw = _spec.BaselinePrediction;
        foreach (var tree in _spec.Trees)
        {
            var idx = 0;
            while (!tree[idx].IsLeaf)
            {
                var node = tree[idx];
                idx = x[node.FeatureIdx] <= node.NumThreshold ? node.Left : node.Right;
            }

            raw += tree[idx].Value;
        }

        var exponent = (_spec.PlattScaling.A * raw) + _spec.PlattScaling.B;
        double prob;
        if (exponent >= 0.0)
        {
            var z = Math.Exp(-exponent);
            prob = z / (1.0 + z);
        }
        else
        {
            prob = 1.0 / (1.0 + Math.Exp(exponent));
        }

        return (raw, prob);
    }

    private static (string Category, string Decision) ClassifyAdvisoryRisk(
        double riskScore,
        double elevatedThreshold,
        double reviewThreshold)
    {
        if (riskScore >= reviewThreshold)
        {
            return ("High", "ReviewRecommended");
        }

        if (riskScore >= elevatedThreshold)
        {
            return ("Medium", "ElevatedMonitoring");
        }

        return ("Low", "StandardMonitoring");
    }

    private static string BuildExplanationSummary(
        CardSimTransactionFeatures features,
        double riskScore,
        string category,
        string decision,
        double elevatedThreshold,
        double reviewThreshold,
        IReadOnlyList<RiskFeatureContributionDto> contributions)
    {
        var channelText = features.Remote == 1 ? "remote card-not-present" : "in-person POS";
        var cardText = features.CreditCard == 1 ? "credit card" : "debit card";
        var topPositive = contributions
            .Where(c => c.Direction == "increases_risk")
            .Take(2)
            .Select(c => $"{c.Feature}={c.Value.ToString("0.##", CultureInfo.InvariantCulture)} (Δ+{c.ScoreDelta.ToString("0.0000", CultureInfo.InvariantCulture)})")
            .ToArray();

        var driverPhrase = topPositive.Length > 0
            ? $"Primary upward risk drivers: {string.Join(", ", topPositive)}."
            : "No individual feature elevated risk above the non-fraud training median baseline.";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"Post-transaction advisory CardSim evaluation ({category} risk, score {riskScore:0.0000}, decision {decision}; thresholds elevated>={elevatedThreshold:0.00}, review>={reviewThreshold:0.00}) for simulated {channelText} {cardText} transaction of {features.Amount:0.00} USD at hour {features.Hour}:00 UTC (distance {features.Distance:0.0}). {driverPhrase} Advisory assessment only (post-transaction); ledger posting was committed first and never blocked.");
    }

    private static PortableCardSimModelSpec LoadEmbeddedSpec()
    {
        var assembly = typeof(CardSimJsonModelEvaluator).Assembly;
        using var stream = assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException($"Embedded CardSim model resource '{EmbeddedResourceName}' was not found.");
        return JsonSerializer.Deserialize<PortableCardSimModelSpec>(stream)
            ?? throw new InvalidOperationException("Embedded CardSim model resource could not be deserialized.");
    }

    internal sealed class PortableCardSimModelSpec
    {
        [JsonPropertyName("model_name")]
        public string ModelName { get; set; } = string.Empty;

        [JsonPropertyName("model_version")]
        public string ModelVersion { get; set; } = string.Empty;

        [JsonPropertyName("feature_schema_version")]
        public string FeatureSchemaVersion { get; set; } = string.Empty;

        [JsonPropertyName("feature_names")]
        public List<string> FeatureNames { get; set; } = [];

        [JsonPropertyName("elevated_threshold")]
        public double ElevatedThreshold { get; set; }

        [JsonPropertyName("review_threshold")]
        public double ReviewThreshold { get; set; }

        [JsonPropertyName("reference_baseline")]
        public Dictionary<string, double> ReferenceBaseline { get; set; } = [];

        [JsonPropertyName("baseline_prediction")]
        public double BaselinePrediction { get; set; }

        [JsonPropertyName("platt_scaling")]
        public PlattScalingSpec PlattScaling { get; set; } = new();

        [JsonPropertyName("trees")]
        public List<List<PortableTreeNode>> Trees { get; set; } = [];

        [JsonPropertyName("limitations")]
        public List<string> Limitations { get; set; } = [];
    }

    internal sealed class PlattScalingSpec
    {
        [JsonPropertyName("a")]
        public double A { get; set; }

        [JsonPropertyName("b")]
        public double B { get; set; }
    }

    internal sealed class PortableTreeNode
    {
        [JsonPropertyName("is_leaf")]
        public bool IsLeaf { get; set; }

        [JsonPropertyName("value")]
        public double Value { get; set; }

        [JsonPropertyName("feature_idx")]
        public int FeatureIdx { get; set; }

        [JsonPropertyName("num_threshold")]
        public double NumThreshold { get; set; }

        [JsonPropertyName("left")]
        public int Left { get; set; }

        [JsonPropertyName("right")]
        public int Right { get; set; }
    }
}
