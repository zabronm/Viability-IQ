using Microsoft.AspNetCore.Components;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.FinancialModels;
using ViabilityIQ.Shared.SharedModels;

namespace ViabilityIQ.Web.Components.Pages_Assessments;

public partial class AssessmentHistoryPage
{
    [Parameter] public long AssessmentId { get; set; }
    [Inject] private IAssessmentVersionService VersionService { get; set; } = default!;
    [Inject] private IGenericDataRepository<Assessment> AssessmentRepository { get; set; } = default!;
    [Inject] private ILogger<AssessmentHistoryPage> Logger { get; set; } = default!;

    private Assessment? Assessment { get; set; }
    private IReadOnlyList<AssessmentVersionHistoryItem> Versions { get; set; } = [];
    private AssessmentVersionComparison? Comparison { get; set; }
    private long? BaselineVersionId { get; set; }
    private long? ComparisonVersionId { get; set; }
    private string VersionName { get; set; } = string.Empty;
    private string? ChangeSummary { get; set; }
    private string? ErrorMessage { get; set; }
    private string? FormErrorMessage { get; set; }
    private string? ComparisonError { get; set; }
    private string? SuccessMessage { get; set; }
    private bool IsLoading { get; set; } = true;
    private bool IsSaving { get; set; }
    private bool IsComparing { get; set; }
    private long _loadedAssessmentId;

    protected override async Task OnParametersSetAsync()
    {
        if (_loadedAssessmentId == AssessmentId && Assessment is not null)
        {
            return;
        }

        _loadedAssessmentId = AssessmentId;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        IsLoading = true;
        ErrorMessage = null;
        Comparison = null;
        try
        {
            Assessment = await AssessmentRepository.GetByIdAsync(AssessmentId)
                ?? throw new KeyNotFoundException("The selected assessment could not be found.");
            Versions = await VersionService.GetHistoryAsync(AssessmentId);
            SetDefaultComparisonVersions();
        }
        catch (Exception exception)
        {
            Assessment = null;
            Versions = [];
            ErrorMessage = "Assessment history could not be loaded. Verify your access and try again.";
            Logger.LogError(exception, "Loading history failed for assessment {AssessmentId}", AssessmentId);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task CreateCheckpointAsync()
    {
        FormErrorMessage = null;
        SuccessMessage = null;
        if (string.IsNullOrWhiteSpace(VersionName))
        {
            FormErrorMessage = "Enter a name for this checkpoint.";
            return;
        }

        IsSaving = true;
        try
        {
            var version = await VersionService.CreateCheckpointAsync(
                AssessmentId, VersionName, ChangeSummary);
            VersionName = string.Empty;
            ChangeSummary = null;
            Versions = await VersionService.GetHistoryAsync(AssessmentId);
            SetDefaultComparisonVersions();
            SuccessMessage = $"Checkpoint V{version.VersionNumber} saved.";
        }
        catch (Exception exception)
        {
            FormErrorMessage = "The checkpoint could not be saved. Check the details and try again.";
            Logger.LogError(exception, "Creating a checkpoint failed for assessment {AssessmentId}", AssessmentId);
        }
        finally
        {
            IsSaving = false;
        }
    }

    private async Task CompareAsync()
    {
        Comparison = null;
        ComparisonError = null;
        if (!BaselineVersionId.HasValue || !ComparisonVersionId.HasValue)
        {
            ComparisonError = "Select two versions to compare.";
            return;
        }

        IsComparing = true;
        try
        {
            Comparison = await VersionService.CompareAsync(
                AssessmentId, BaselineVersionId.Value, ComparisonVersionId.Value);
        }
        catch (Exception exception)
        {
            ComparisonError = "The selected versions could not be compared. Choose two different versions and try again.";
            Logger.LogError(
                exception,
                "Comparing assessment versions failed for assessment {AssessmentId}",
                AssessmentId);
        }
        finally
        {
            IsComparing = false;
        }
    }

    private void SetDefaultComparisonVersions()
    {
        if (Versions.Count >= 2)
        {
            BaselineVersionId = Versions[1].AssessmentVersionId;
            ComparisonVersionId = Versions[0].AssessmentVersionId;
        }
        else
        {
            BaselineVersionId = Versions.FirstOrDefault()?.AssessmentVersionId;
            ComparisonVersionId = null;
        }
    }

    private static string ChangeClass(decimal change) =>
        change > 0m ? "text-success fw-semibold"
        : change < 0m ? "text-danger fw-semibold"
        : "text-muted";
}
