namespace ViabilityIQ.Shared.FinancialModels;

public sealed record AssessmentVersionHistoryItem(
    long AssessmentVersionId,
    long AssessmentId,
    int VersionNumber,
    string VersionName,
    string? ChangeSummary,
    string CaptureType,
    int SnapshotSchemaVersion,
    DateTime CreatedDate,
    long CreatedBy);

public sealed class AssessmentVersionComparison
{
    public AssessmentVersionHistoryItem Baseline { get; init; } = default!;
    public AssessmentVersionHistoryItem Comparison { get; init; } = default!;
    public IReadOnlyList<AssessmentVersionMetricComparison> SummaryMetrics { get; init; } = [];
    public IReadOnlyList<AssessmentVersionMonthlyComparison> MonthlyMetrics { get; init; } = [];
}

public sealed record AssessmentVersionMetricComparison(
    string Name,
    decimal BaselineValue,
    decimal ComparisonValue)
{
    public decimal Change => ComparisonValue - BaselineValue;
}

public sealed record AssessmentVersionMonthlyComparison(
    int MonthNumber,
    decimal BaselineRevenue,
    decimal ComparisonRevenue,
    decimal BaselineProfitBeforeTax,
    decimal ComparisonProfitBeforeTax,
    decimal BaselineClosingBank,
    decimal ComparisonClosingBank,
    decimal BaselineClosingLoanBalance,
    decimal ComparisonClosingLoanBalance);
