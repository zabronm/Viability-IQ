using Microsoft.AspNetCore.Components;
using ViabilityIQ.Application.Dtos;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Infrastructure.Repositories;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Web.Services;


namespace ViabilityIQ.Web.Components.Pages_Assessments.PageFormComponents
{
    public partial class AssessmentLoansListComponent
    {

        [Inject] ISessionService? sessionService { get; set; }
        [Inject] IGenericDataRepository<AssessmentLoanDto>? AssessmentLoanRepository { get; set; }
        [Inject] MasterDataService? MasterData { get; set; }
        [Inject] private ToastService Toast { get; set; } = default!;
        [Parameter] public long AssessmentId { get; set; }
        [Parameter] public EventCallback<long> OnEditRequested { get; set; }

        private IEnumerable<AssessmentLoanDto> Loans { get; set; } = Enumerable.Empty<AssessmentLoanDto>();
        private bool IsComponentLoading { get; set; } = true;

        protected override async Task OnParametersSetAsync()
        {
            await LoadAssessmentLoanAsync();
        }

        public async Task RefreshAsync()
        {
            await LoadAssessmentLoanAsync();
            StateHasChanged();
        }

        private async Task LoadAssessmentLoanAsync()
        {
            try
            {
                IsComponentLoading = true;
                StateHasChanged();

                if (AssessmentId <= 0)
                {
                    throw new InvalidOperationException("A valid assessment is required to load loans.");
                }

                var rawRecords = await MasterData!.GetAssessmentLoansByIdAsync(AssessmentId);
                if (rawRecords != null)
                {
                    Loans = rawRecords
                        .Where(x => x.AssessmentId == AssessmentId)
                        .ToList();
                }
                else
                {
                    Loans = Enumerable.Empty<AssessmentLoanDto>();
                }
            }
            catch (Exception ex)
            {
                Toast.ShowError(
                    $"Could not refresh assessment loans: {ex.Message}",
                    sessionService?.AppTitle ?? "Loans");
            }
            finally
            {
                IsComponentLoading = false;
                await InvokeAsync(StateHasChanged);
            }
        }

        public async Task RefreshListAsync()
        {
            await LoadAssessmentLoanAsync();
        }

        
        /// Evaluates numeric markup thresholds and returns explicit design presentation tokens
        
        private string GetMarkupBadgeClass(decimal markupPercent) => markupPercent switch
        {
            < 5.00m => "bg-danger text-white",
            >= 5.00m and < 15.00m => "bg-warning text-dark",
            >= 15.00m and < 30.00m => "bg-info text-dark",
            >= 30.00m and <= 50.00m => "bg-success text-white",
            _ => "bg-white text-dark border border-danger" // > 50 design block setup
        };

        private string GetInterestBadgeClass(decimal markupPercent) => markupPercent switch
        {
            <= 9.00m => "bg-info text-black",
            > 9.00m and < 15.00m => "bg-warning text-dark",
            >15.00m => "bg-danger text-white",           
            _ => "bg-white text-dark border border-danger" // > 50 design block setup
        };
    }
}
