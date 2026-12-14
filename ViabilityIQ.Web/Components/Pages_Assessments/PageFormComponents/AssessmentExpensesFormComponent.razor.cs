using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading.Tasks;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages_Assessments.PageFormComponents
{
    public partial class AssessmentExpensesFormComponent : ComponentBase
    {
        #region Injected Dependencies

        [Inject] private ISessionService sessionService { get; set; } = default!;
        [Inject] private ZabOffCanvasService? zabCanvasService { get; set; }
        [Inject] private IGenericDataRepository<AssessmentExpenses> DataRepository { get; set; } = default!;
        [Inject] private IGenericDataRepository<ExpenseItems> ExpenseItemsRepository { get; set; } = default!;
        [Inject] private IProjectionStateManager? projectionStateManager { get; set; }
        [Inject] private ILogger<AssessmentExpensesFormComponent>? Logger { get; set; }

        #endregion

        #region Parameters

        [Parameter] public AssessmentExpenses? ExpenseContext { get; set; }

        #endregion

        #region Private Fields

        private AssessmentExpenses FormModel { get; set; } = new();
        private decimal[] MonthlyValues { get; set; } = new decimal[12];
        private decimal BulkAnnualValueTarget { get; set; }
        private bool IsSubmitting { get; set; } = false;
        private bool IsCustomExpenseItem { get; set; }
        private bool HasInitializedContext { get; set; }
        private long InitializedExpenseId { get; set; }
        private long InitializedAssessmentId { get; set; }
        private bool IsManufacturingMode =>
            sessionService.AssessmentModeId is (int)AssessmentMode.ManufacturingSimplified
                or (int)AssessmentMode.Manufacturing;
        private bool CanClassifyDirectCosts =>
            IsManufacturingMode
            || sessionService.AssessmentModeId == (int)AssessmentMode.Service;
        private string DirectCostLabel => sessionService.AssessmentModeId == (int)AssessmentMode.Service
            ? "Direct service cost"
            : IsMonthlyEstimateManufacturingMode ? "Production labour / overhead" : "Direct production cost";
        private string DirectCostDescription => sessionService.AssessmentModeId == (int)AssessmentMode.Service
            ? "Classify costs directly required to deliver the service as cost of sales."
            : IsMonthlyEstimateManufacturingMode
                ? "Include eligible production labour and overhead in the production-cost flow. Enter raw-material purchases in Manufacturing, not here."
                : "Classify direct production costs as cost of goods sold.";
        private bool IsMonthlyEstimateManufacturingMode =>
            sessionService.AssessmentModeId == (int)AssessmentMode.Manufacturing;
        private long ExpenseItemLookupId
        {
            get => FormModel.ExpenseItemId ?? 0;
            set
            {
                FormModel.ExpenseItemId = value > 0 ? value : null;
                FormModel.ExpenseItemName = null;
            }
        }

        #endregion

        #region Lifecycle Methods

        protected override void OnParametersSet()
        {
            long assessmentId = sessionService.AssessmentId ?? 0;
            var expenseId = ExpenseContext?.AssessmentExpenseId ?? 0;
            if (HasInitializedContext
                && InitializedExpenseId == expenseId
                && InitializedAssessmentId == assessmentId)
            {
                return;
            }

            HasInitializedContext = true;
            InitializedExpenseId = expenseId;
            InitializedAssessmentId = assessmentId;

            if (ExpenseContext != null && ExpenseContext.AssessmentExpenseId > 0)
            {
                IsCustomExpenseItem = ExpenseContext.ExpenseItemId is null
                    && !string.IsNullOrWhiteSpace(ExpenseContext.ExpenseItemName);
                // Clone existing record
                FormModel = new AssessmentExpenses
                {
                    AssessmentId = assessmentId,
                    AssessmentExpenseId = ExpenseContext.AssessmentExpenseId,
                    Description = ExpenseContext.Description,
                    ExpenseTypeId = ExpenseContext.ExpenseTypeId,
                    ExpenseItemId = ExpenseContext.ExpenseItemId,
                    ExpenseItemName = ExpenseContext.ExpenseItemName,
                    IsDirectorWages = ExpenseContext.IsDirectorWages,
                    IsDirectProductionCost = ExpenseContext.IsDirectProductionCost,
                    blSendToCashBook = ExpenseContext.blSendToCashBook,
                    blSameMonthlyAmountUsed = ExpenseContext.blSameMonthlyAmountUsed,
                    SameMonthlyAmount = ExpenseContext.SameMonthlyAmount,
                    blPercentageOfSalesUsed = ExpenseContext.blPercentageOfSalesUsed,
                    PercentageOfSalesRate = ExpenseContext.PercentageOfSalesRate,
                    Month_1 = ExpenseContext.Month_1,
                    Month_2 = ExpenseContext.Month_2,
                    Month_3 = ExpenseContext.Month_3,
                    Month_4 = ExpenseContext.Month_4,
                    Month_5 = ExpenseContext.Month_5,
                    Month_6 = ExpenseContext.Month_6,
                    Month_7 = ExpenseContext.Month_7,
                    Month_8 = ExpenseContext.Month_8,
                    Month_9 = ExpenseContext.Month_9,
                    Month_10 = ExpenseContext.Month_10,
                    Month_11 = ExpenseContext.Month_11,
                    Month_12 = ExpenseContext.Month_12
                };
                MonthlyValues = FormModel.MonthlyValues;
            }
            else
            {
                IsCustomExpenseItem = false;
                FormModel = new() { AssessmentId = assessmentId };
                MonthlyValues = new decimal[12];
            }
        }

        private void OnCustomExpenseItemChanged(ChangeEventArgs args)
        {
            IsCustomExpenseItem = args.Value is bool enabled && enabled;
            if (IsCustomExpenseItem)
            {
                FormModel.ExpenseItemId = null;
            }
            else
            {
                FormModel.ExpenseItemName = null;
            }
        }

        #endregion

        #region Private Methods

        private void ApplyMonthlyAllocation()
        {
            // Sets every month to the specified amount
            for (int i = 0; i < 12; i++)
            {
                MonthlyValues[i] = FormModel.SameMonthlyAmount;
            }
        }

        private void DistributeAnnualExpensesEvenly()
        {
            decimal slice = Math.Round(BulkAnnualValueTarget / 12m, 0);
            for (int i = 0; i < 12; i++) MonthlyValues[i] = slice;
        }

        private void ToggleSalesPercentage()
        {
            if (!FormModel.blPercentageOfSalesUsed)
            {
                FormModel.PercentageOfSalesRate = 0;
            }
        }

        private async Task ExecuteSaveWorkflowAsync()
        {
            if (FormModel == null || IsSubmitting) return;

            try
            {
                IsSubmitting = true;
                var isNewRecord = FormModel.AssessmentExpenseId == 0;
                FormModel.MonthlyValues = MonthlyValues;
                if (IsCustomExpenseItem)
                {
                    var customName = FormModel.ExpenseItemName?.Trim();
                    if (string.IsNullOrWhiteSpace(customName) || customName.Length > 255)
                    {
                        await zabCanvasService!.PublishResultAsync(
                            new SaveResult { Success = false, Message = "Enter an expense item name of 1 to 255 characters." });
                        return;
                    }

                    FormModel.ExpenseItemId = null;
                    FormModel.ExpenseItemName = customName;
                }
                else
                {
                    if (FormModel.ExpenseItemId is not > 0)
                    {
                        await zabCanvasService!.PublishResultAsync(
                            new SaveResult { Success = false, Message = "Select an expense item or enter an assessment-specific item." });
                        return;
                    }

                    var expenseItem = await ExpenseItemsRepository.GetByIdAsync(FormModel.ExpenseItemId.Value);
                    if (expenseItem is null || !expenseItem.Active)
                    {
                        await zabCanvasService!.PublishResultAsync(
                            new SaveResult { Success = false, Message = "The selected expense item is no longer active. Choose another item." });
                        return;
                    }

                    FormModel.ExpenseItemName = expenseItem.ExpenseItemName;
                }

                if (!CanClassifyDirectCosts)
                {
                    FormModel.IsDirectProductionCost = false;
                }

                if (FormModel.IsDirectorWages)
                {
                    if ((FormModel.ExpenseItemId is not > 0
                         && string.IsNullOrWhiteSpace(FormModel.ExpenseItemName))
                        || FormModel.ExpenseTypeId <= 0)
                    {
                        await zabCanvasService!.PublishResultAsync(
                            new SaveResult { Success = false, Message = "Select an expense type and item for director wages." });
                        return;
                    }

                    var existingWageRow = (await DataRepository.GetAllAsync(x =>
                        x.AssessmentId == FormModel.AssessmentId
                        && x.Active
                        && x.IsDirectorWages
                        && x.AssessmentExpenseId != FormModel.AssessmentExpenseId)).Any();
                    if (existingWageRow)
                    {
                        await zabCanvasService!.PublishResultAsync(
                            new SaveResult { Success = false, Message = "This assessment already has a director-wages expense. Edit that line instead of adding another." });
                        return;
                    }
                }

                Logger?.LogInformation(
                    "Saving expense for assessment {AssessmentId}",
                    FormModel.AssessmentId);

                bool isExecutionSuccess = await DataRepository.SaveAsync(FormModel);

                if (isExecutionSuccess)
                {
                    var result = isNewRecord
                        ? SaveResult.SavedAndNew(FormModel, "Expense details saved successfully.")
                        : SaveResult.SavedAndClose(FormModel, "Expense details updated successfully.");

                    // ✅ TRIGGER CASHFLOW RECALCULATION
                    Logger?.LogInformation(
                        "Invalidating cashflow after expense save for assessment {AssessmentId}",
                        FormModel.AssessmentId);

                    await projectionStateManager!.InvalidateDataAsync("expenses", FormModel.AssessmentId, FormModel.AssessmentId);

                    await zabCanvasService!.PublishResultAsync(result);

                    if (result.ClearForm)
                        ClearForm();
                }
                else
                {
                    await zabCanvasService!.PublishResultAsync(
                        new SaveResult { Success = false, Message = "Failed to save expense" });
                }
            }
            catch (Exception ex)
            {
                Logger?.LogError(ex, "Error saving expense for assessment {AssessmentId}", FormModel.AssessmentId);
                await zabCanvasService!.PublishResultAsync(
                    new SaveResult { Success = false, Message = $"Error: {ex.Message}" });
            }
            finally
            {
                IsSubmitting = false;
            }
        }

        private void ClearForm()
        {
            FormModel = new AssessmentExpenses
            {
                AssessmentId = sessionService.AssessmentId ?? 0
            };

            IsCustomExpenseItem = false;
            MonthlyValues = new decimal[12];
            BulkAnnualValueTarget = 0;
            StateHasChanged();
        }

        private async Task CancelFormAsync() => await zabCanvasService!.HideAsync(SaveResult.Cancel());

        #endregion
    }
}