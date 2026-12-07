using Microsoft.AspNetCore.Components;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Infrastructure.Repositories;
using ViabilityIQ.Shared.FinancialModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Components.CommonComponents;
using ViabilityIQ.Web.Components.Pages_Assessments.PageFormComponents;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages_Assessments
{
    
    /// AssessmentVATPage - VAT Projections & Schedule Management
    /// Displays 12-month VAT calculations with adjustment capabilities
    /// Uses ZabOffCanvasService for modal interactions
    
    public partial class AssessmentVATPage: IAsyncDisposable
    {
        // ====================================================
        // INJECTIONS
        // ====================================================
        [Inject]
        private MasterDataService? ViqCrudService { get; set; }

        [Inject]
        private ICashflowProjectionService? cashflowProjectionService { get; set; }

        [Inject]
        private ISessionService? sessionService { get; set; }

        [Inject]
        private ZabOffCanvasService? zabCanvasService { get; set; }

        [Inject]
        private ToastService? _Toast { get; set; }

        [Inject]
        private IProjectionStateManager? projectionStateManager { get; set; }

        [Inject]
        private ILogger<AssessmentSalesPage>? Logger { get; set; }

        // ====================================================
        // PARAMETERS
        // ====================================================
        [Parameter]
        public long AssessmentId { get; set; }

        [Parameter]
        public EventCallback<SaveResult> OnSaveComplete { get; set; }

        // ====================================================
        // PRIVATE FIELDS - DATA
        // ====================================================
        private IReadOnlyList<MonthlyVatProjection> VatSchedule { get; set; } =
            Array.Empty<MonthlyVatProjection>();
        private long LoadedAssessmentId { get; set; }
        private string? LoadError { get; set; }
        private bool IsLegacyCompletedProjection { get; set; }

        private decimal TotalVatAbleSales => VatSchedule.Sum(x => x.TaxableSales);
        private decimal TotalVatAblePurchases => VatSchedule.Sum(x => x.TaxablePurchases);
        private decimal TotalOutputVat => VatSchedule.Sum(x => x.OutputVat + x.AdjustmentOutputVat);
        private decimal TotalInputVat => VatSchedule.Sum(x => x.InputVat);
        private decimal TotalNetVatPayable => VatSchedule.Sum(x => x.VatPayable);
        private decimal VatRecoveryRate => TotalOutputVat == 0m
            ? 0m
            : TotalInputVat / TotalOutputVat * 100m;

        // ====================================================
        // PRIVATE FIELDS - STATE
        // ====================================================
        private bool IsLoading { get; set; } = true;
        private bool blAlert { get; set; } = true;
        private ViqAlertComponent.AlertSeverity AlertSeverity { get; set; } = ViqAlertComponent.AlertSeverity.Warning;
        private string AlertHeading { get; set; } = "VAT:";
        private string AlertMessage { get; set; } = "Supply VAT calculation details and adjustments in this section.";

        // ====================================================
        // LIFECYCLE
        // ====================================================
        protected override Task OnInitializedAsync()
        {
            if (projectionStateManager != null)
            {
                projectionStateManager.ProjectionChanged += OnProjectionChanged;
                Logger?.LogDebug("AssessmentVATPage subscribed to ProjectionChanged events");
            }

            return Task.CompletedTask;
        }

        protected override async Task OnParametersSetAsync()
        {
            if (LoadedAssessmentId == AssessmentId)
            {
                return;
            }

            LoadedAssessmentId = AssessmentId;
            await LoadVatScheduleAsync();
        }

        // ====================================================
        // EVENT HANDLERS
        // ====================================================

        
        /// Handle submit data action
        
        private async Task HandleSubmitData()
        {
            try
            {
                // Execute your SQL Stored Procedures or API services here
                // e.g., await VATService.SaveAsync(AssessmentId, model);

                var result = new SaveResult
                {
                    Success = true,
                    ClosePanel = true,  // true closes drawer, false keeps it open
                    Message = "VAT configuration updated successfully."
                };

                // Fire event back to main orchestrator page
                await OnSaveComplete.InvokeAsync(result);
            }
            catch (Exception ex)
            {
                await OnSaveComplete.InvokeAsync(new SaveResult
                {
                    Success = false,
                    Message = $"Save aborted: {ex.Message}"
                });
            }
        }

        
        /// Open VAT Adjustment OffCanvas using ZabOffCanvasService
        
        private async Task OpenAdjustmentOffCanvas()
        {
            try
            {
                if (zabCanvasService == null)
                {
                    _Toast?.ShowError("Canvas service not available", "Error");
                    return;
                }

                // ✅ Show VAT Adjustment component using ZabOffCanvasService
                await zabCanvasService.ShowAsync(new CanvasRequest
                {
                    Title = "Adjust VAT Schedule",
                    Width = 400,
                    ComponentType = typeof(VatAdjustmentComponent),
                    Parameters = new Dictionary<string, object>
                    {                        
                        { "AssessmentId", AssessmentId }
                    },                    
                    ResultCallback = async (result) => await ProcessVATAdjustmentResult(result)
                });

                Logger?.LogInformation("VAT Adjustment OffCanvas opened for assessment {AssessmentId}", AssessmentId);
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "Error opening VAT adjustment offcanvas");
                _Toast?.ShowError($"Error opening adjustment panel: {ex.Message}", "Error");
            }
        }

        
        /// Handle VAT adjustments saved from offcanvas
        
        private async Task ProcessVATAdjustmentResult(SaveResult result)
        {
            try
            {
                if (result.Success)
                {
                    _Toast?.ShowSuccess(result.Message ?? "VAT adjustments saved successfully", "Success");
                    Logger?.LogInformation("VAT adjustments saved for assessment {AssessmentId}", AssessmentId);

                    await LoadVatScheduleAsync();
                }
                else
                {
                    _Toast?.ShowError(result.Message ?? "Failed to save VAT adjustments", "Error");
                    Logger?.LogWarning("VAT adjustment save failed: {Message}", result.Message);
                }
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "Error processing VAT adjustment result");
                _Toast?.ShowError($"Error processing result: {ex.Message}", "Error");
            }

            await Task.CompletedTask;
        }

        
        /// Export VAT report (placeholder)
        
        private void ExportReport()
        {
            try
            {
                _Toast?.ShowInfo("Export functionality coming soon", "Export");
                Logger?.LogInformation("Export report requested for assessment {AssessmentId}", AssessmentId);
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "Error exporting VAT report");
                _Toast?.ShowError($"Error exporting report: {ex.Message}", "Error");
            }
        }

        
        /// Save all changes to database
        
        private async Task RefreshScheduleAsync()
        {
            await LoadVatScheduleAsync();
        }

        
        /// Handle projection state changes
        
        private void OnProjectionChanged(object? sender, ProjectionChangedEventArgs e)
        {
            try
            {
                if (e != null && e.AssessmentId == AssessmentId)
                {
                    Logger?.LogInformation(
                        "VAT data changed externally, refreshing for assessment {AssessmentId}",
                        AssessmentId);

                    InvokeAsync(async () =>
                    {
                        await LoadVatScheduleAsync();
                    });
                }
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "Error handling projection change");
            }
        }

        // ====================================================
        // PRIVATE HELPER METHODS
        // ====================================================

        
        /// Load the assessment-scoped VAT projection.
        
        private async Task LoadVatScheduleAsync()
        {
            IsLoading = true;
            LoadError = null;
            await InvokeAsync(StateHasChanged);

            try
            {
                if (AssessmentId <= 0)
                {
                    throw new InvalidOperationException("A valid assessment is required to load VAT projections.");
                }

                if (cashflowProjectionService is null)
                {
                    throw new InvalidOperationException("The cashflow projection service is unavailable.");
                }

                Logger?.LogInformation(
                    "Loading VAT schedule for assessment {AssessmentId}",
                    AssessmentId);
                var projection = await cashflowProjectionService.CalculateAsync(AssessmentId);
                VatSchedule = projection.VatSchedule;
                IsLegacyCompletedProjection = projection.IsLegacyCompletedProjection;
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "Error loading VAT schedule for assessment {AssessmentId}", AssessmentId);
                VatSchedule = Array.Empty<MonthlyVatProjection>();
                IsLegacyCompletedProjection = false;
                LoadError = "VAT projections could not be loaded. Please retry or contact support if the problem continues.";
            }
            finally
            {
                IsLoading = false;
                await InvokeAsync(StateHasChanged);
            }
        }

        private decimal GetMonthlyValue(Func<MonthlyVatProjection, decimal> selector, int monthIndex)
        {
            return monthIndex >= 0 && monthIndex < VatSchedule.Count
                ? selector(VatSchedule[monthIndex])
                : 0m;
        }

        // ====================================================
        // CLEANUP
        // ====================================================

        async ValueTask IAsyncDisposable.DisposeAsync()
        {
            // Unsubscribe from events
            if (projectionStateManager != null)
            {
                projectionStateManager.ProjectionChanged -= OnProjectionChanged;
            }
            await Task.CompletedTask;
        }
    }
}
