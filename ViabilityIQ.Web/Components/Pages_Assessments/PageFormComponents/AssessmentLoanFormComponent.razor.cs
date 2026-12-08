using Microsoft.AspNetCore.Components;
using System.Globalization;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Infrastructure.Repositories;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages_Assessments.PageFormComponents
{
    public partial class AssessmentLoanFormComponent
    {

        [Inject] ZabOffCanvasService? zabOffCanvasService { get; set; }
        [Inject] ISessionService? sessionService { get; set; }
        [Inject] private IGenericDataRepository<AssessmentLoan> DataRepository { get; set; } = default!;
        [Inject] private IGenericDataRepository<AssessmentLoanRepayment>? loanRepaymentRepository { get; set; }
        [Inject] private MasterDataService? masterDataService { get; set; }
        [Inject] private IFinancialCalculationsEngine? financialEngine { get; set; } = default;                   // ====== CENTRAL HUB FOR ALL CALCULATES 
        [Inject] private ToastService ToastService { get; set; } = default!;

        [Parameter] public long AssessmentId { get; set; }
        [Parameter] public long AssessmentLoanId { get; set; }
        [Parameter] public EventCallback<SaveResult> OnSaveComplete { get; set; }
        [Parameter] public bool ShowSaveFeedback { get; set; }


        private AssessmentLoan? Model { get; set; }
        private AssessmentLoanRepayment? LoanRepaymentModel { get; set; }

        private SaveResult executionFeedbackPackage = new();

        private bool isExecutionSuccess = false;
        private bool isNewLoan { get; set; }
        private bool IsLoading { get; set; } = true;
        private bool IsSubmitting { get; set; } = false;
        private decimal CalculatedMonthlyRepayment
        {
            get
            {
                if (Model is null
                    || Model.LoanBalanceAtAssessmentDate <= 0m
                    || Model.RepaymentPeriodMonths <= 0
                    || Model.InterestRatePerAnnum < 0m)
                {
                    return 0m;
                }

                return financialEngine!.CalculateLoan(
                    Model,
                    LoanCalculationMethodsEnums.ReducingBalance).MonthlyRepayment;
            }
        }

        protected override async Task OnInitializedAsync()
        {
            await HydrateFormStateDataAsync();

            if (Model is null && !string.IsNullOrWhiteSpace(executionFeedbackPackage.Message))
            {
                ShowSaveResultFeedback(executionFeedbackPackage);

                if (OnSaveComplete.HasDelegate)
                {
                    await OnSaveComplete.InvokeAsync(executionFeedbackPackage);
                }

                await zabOffCanvasService!.PublishResultAsync(executionFeedbackPackage);
            }
        }

        private async Task HydrateFormStateDataAsync()
        {
            try
            {
                IsLoading = true;

                if (AssessmentId <= 0)
                {
                    throw new InvalidOperationException("A valid assessment is required to manage a loan.");
                }

                if (AssessmentLoanId > 0)
                {
                    // Mode A: EDIT mode configuration target load
                    var existingRecord = await DataRepository.GetByIdAsync(AssessmentLoanId);
                    if (existingRecord is not null && existingRecord.AssessmentId == AssessmentId)
                    {
                        Model = existingRecord;
                    }
                    else
                    {
                        executionFeedbackPackage = new()
                        {
                            Success = false,
                            ClosePanel = false,
                            Message = $"Loan #{AssessmentLoanId} was not found for this assessment."
                        };
                    }
                }
                else
                {
                    // Mode B: CREATE mode clean canvas allocation blueprint initialization
                    Model = new AssessmentLoan
                    {
                        AssessmentLoanId = 0, // Signals repo to trigger an automated SQL INSERT statement
                        AssessmentId = AssessmentId,
                        Active = true,
                        Remarks = string.Empty,
                        CreatedDate = DateTime.UtcNow,
                        ModifiedDate = DateTime.UtcNow
                    };
                }
            }
            catch (Exception ex)
            {
                executionFeedbackPackage = new()
                {
                    Success = false,
                    ClosePanel = false,
                    Message = $"Error encountered: {ex.Message}"
                };
            }
            finally
            {
                IsLoading = false;
            }
        }


        public async Task ExecuteSaveWorkflow()
        {
            if (Model == null || IsSubmitting) return;

            try
            {
                IsSubmitting = true;
                if (AssessmentId <= 0 || Model.AssessmentId != AssessmentId)
                {
                    throw new InvalidOperationException("The loan does not belong to the active assessment.");
                }

                isNewLoan = Model.AssessmentLoanId == 0 ? true : false;
                Model.ActualRepaymentAmount = CalculatedMonthlyRepayment;

                isExecutionSuccess = await DataRepository.SaveAsync(Model);

                if (isExecutionSuccess)
                {
                    if (!isNewLoan)
                    {
                        //============== DELETE (SET ACTIVE =FALSE) ==== UPDATE existing loan record, no need to update repayments
                        var str_sql = "UPDATE tblAssessmentLoanRepayment SET [Active]=@parActive WHERE (AssessmentLoanId = @parAssessmentLoanId)";
                        await masterDataService!.ExecuteCommandAsync(str_sql, new { parActive = false, parAssessmentLoanId = Model.AssessmentLoanId });
                    }


                    //============== write record into Loan repayments === call the financial engine 
                    var repaymentRecords = financialEngine!.BuildRepaymentRecords(Model, LoanCalculationMethodsEnums.ReducingBalance);
                    if (repaymentRecords != null)
                    {
                        foreach (var _record in repaymentRecords)
                        {
                            await loanRepaymentRepository!.SaveAsync(_record);
                        }
                    }

                    executionFeedbackPackage = isNewLoan
                        ? SaveResult.SavedAndNew(Model, "Loan and repayment schedule saved successfully.")
                        : SaveResult.SavedAndClose(Model, "Loan and repayment schedule updated successfully.");
                }
                else
                {
                    executionFeedbackPackage = SaveResult.Failed("Error encountered, could not save/update loan. Please retry,");
                }
            }
            catch (Exception ex)
            {
                executionFeedbackPackage = new SaveResult
                {
                    Success = false,
                    ClosePanel = false,
                    Message = $"Critical error encountered: {ex.Message}"
                };
            }
            finally
            {
                ShowSaveResultFeedback(executionFeedbackPackage);

                if (OnSaveComplete.HasDelegate)
                {
                    await OnSaveComplete.InvokeAsync(executionFeedbackPackage);
                }

                await zabOffCanvasService!.PublishResultAsync(executionFeedbackPackage);
                if (executionFeedbackPackage.ClearForm)
                {
                    Model = new AssessmentLoan
                    {
                        AssessmentLoanId = 0,
                        AssessmentId = AssessmentId,
                        Active = true,
                        Remarks = string.Empty,
                        CreatedDate = DateTime.UtcNow,
                        ModifiedDate = DateTime.UtcNow
                    };
                }
                IsSubmitting = false;
            }
        }

        private void ShowSaveResultFeedback(SaveResult result)
        {
            if (!ShowSaveFeedback)
            {
                return;
            }

            if (result.Success)
            {
                ToastService.ShowSuccess(result.Message, sessionService?.AppTitle ?? "Success");
            }
            else
            {
                ToastService.ShowError(result.Message, sessionService?.AppTitle ?? "Error");
            }
        }
    }
}