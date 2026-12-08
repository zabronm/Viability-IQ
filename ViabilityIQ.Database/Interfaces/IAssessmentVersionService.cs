using ViabilityIQ.Shared.FinancialModels;

namespace ViabilityIQ.Application.Interfaces;

public interface IAssessmentVersionService
{
    Task<IReadOnlyList<AssessmentVersionHistoryItem>> GetHistoryAsync(
        long assessmentId,
        CancellationToken cancellationToken = default);

    Task<AssessmentVersionHistoryItem> CreateCheckpointAsync(
        long assessmentId,
        string versionName,
        string? changeSummary,
        CancellationToken cancellationToken = default);

    Task<AssessmentVersionComparison> CompareAsync(
        long assessmentId,
        long baselineVersionId,
        long comparisonVersionId,
        CancellationToken cancellationToken = default);

    Task<AssessmentVersionHistoryItem> CompleteAndCaptureAsync(
        long assessmentId,
        CancellationToken cancellationToken = default);
}
