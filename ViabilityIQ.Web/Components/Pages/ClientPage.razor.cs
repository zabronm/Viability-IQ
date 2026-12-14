using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using ViabilityIQ.Application.Dtos;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.FinancialModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Components.CommonComponents;
using ViabilityIQ.Web.Components.Pages.PageFormComponents;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages
{
    public partial class ClientPage : IAsyncDisposable
    {
        [Inject] IReadOnlyRepository<ClientDto, long>? ClientRepository { get; set; }
        [Inject] private IGenericDataRepository<Client> clientGenRepository { get; set; } = default!;
        [Inject] private IGenericDataRepository<Business> businessGenRepository { get; set; } = default!;
        [Inject] private IGenericDataRepository<BusinessSector> businessSectorRepository { get; set; } = default!;
        [Inject] private IGenericDataRepository<Assessment> assessmentGenRepository { get; set; } = default!;
        [Inject] private ICashflowProjectionService cashflowProjectionService { get; set; } = default!;
        [Inject] ISessionService? sessionService { get; set; }
        [Inject] ToastService? _Toast { get; set; }
        [Inject] private ILogger<ClientPage> Logger { get; set; } = default!;
        [Inject] OffCanvasStateService? OffcanvasService { get; set; } = default!;
        [Inject] private IJSRuntime JS { get; set; } = default!;
        [Inject] private IPdfExportService PdfService { get; set; } = default!;
        [Inject] private IExcelEPPlusExportService ExcelService { get; set; } = default!;

        //---------------------------------------------------------
        // Alert
        //---------------------------------------------------------
        private ViqAlertComponent.AlertSeverity AlertSeverity = ViqAlertComponent.AlertSeverity.Info;
        private string AlertHeading = "Clients & Businesses";
        private string AlertMessage = "Register clients who will own businesses in your assessments. Provide as accurate and detailed data as possible to ensure more accurate statistics and projections.";

        private List<ZabDataTableAdvanced<ClientDto>.ColumnDefinition<ClientDto>> tableColumns = new();
        private ZabDataTableAdvanced<ClientDto>? clientTable;
        private readonly HashSet<long> expandedClientIds = new();
        private readonly HashSet<long> clientsWithActiveAssessments = new();
        private readonly HashSet<long> loadingBusinessClientIds = new();
        private readonly Dictionary<long, List<ClientBusinessRow>> businessesByClient = new();
        private readonly Dictionary<long, string> businessLoadErrors = new();
        private Dictionary<long, string?> businessSectorNames = new();
        private bool businessSectorsLoaded;

        private bool loadingStateActive = false;

        protected override Task OnInitializedAsync()
        {
            OffcanvasService!.OnShow += HandleCanvasShow;

            tableColumns = new List<ZabDataTableAdvanced<ClientDto>.ColumnDefinition<ClientDto>>
            {
                new() {
                    Title = "Client Name", ServerField = nameof(ClientDto.Client),
                    Value = x => x.Client, Filterable = true
                },
                new() {
                    Title = "Category", ServerField = nameof(ClientDto.ClientTypeName),
                    Value = x => x.ClientTypeName ?? "", Filterable = true
                },
                new() {
                    Title = "Gender", ServerField = nameof(ClientDto.Gender),
                    Value = x => x.Gender ?? "", Filterable = true
                },
                new() {
                    Title = "Class", ServerField = nameof(ClientDto.Race),
                    Value = x => x.Race ?? "", Filterable = true
                },
                new() {
                    Title = "Region", ServerField = nameof(ClientDto.ProvinceName),
                    Value = x => x.ProvinceName ?? "", Filterable = true
                },
                new() {
                    Title = "Mobile", ServerField = nameof(ClientDto.Mobile),
                    Value = x => x.Mobile ?? "", Filterable = true
                },
                new() {
                    Title = "Status",
                    ServerField = nameof(ClientDto.Active),
                    Value = x => x.Active == true ? "Active" : "Inactive",
                    UseBadge = true,
                    Searchable = false,
                    BadgeClass = x => x.Active == true ? "badge-approved" : "badge-rejected"
                }
            };
            return Task.CompletedTask;
        }

        // ✅ Handle when form completes (called by OffcanvasService)
        private async Task HandleCanvasShow(CanvasRequest request)
        {
            // Just acknowledge that the canvas opened
            await Task.CompletedTask;
        }

        private async Task<DataTablePage<ClientDto>> LoadClientPageAsync(
            DataTableQuery query,
            CancellationToken cancellationToken)
        {
            var page = await ClientRepository!.GetPageAsync(query, cancellationToken);
            clientsWithActiveAssessments.Clear();
            if (page.Items.Count == 0)
                return page;

            using var clientLookupConcurrency = new SemaphoreSlim(4);
            var assessmentStates = await Task.WhenAll(page.Items.Select(async client =>
            {
                await clientLookupConcurrency.WaitAsync(cancellationToken);
                try
                {
                    var businesses = await businessGenRepository.GetByFieldAsync(
                        nameof(Business.ClientId),
                        client.ClientId);
                    foreach (var business in businesses)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var assessments = await assessmentGenRepository.GetByFieldAsync(
                            nameof(Assessment.BusinessId),
                            business.BusinessId);
                        if (assessments.Any(assessment => assessment.Active))
                            return (client.ClientId, HasActiveAssessments: true);
                    }

                    return (client.ClientId, HasActiveAssessments: false);
                }
                finally
                {
                    clientLookupConcurrency.Release();
                }
            }));

            foreach (var state in assessmentStates)
            {
                if (state.HasActiveAssessments)
                    clientsWithActiveAssessments.Add(state.ClientId);
            }

            return page;
        }

        private string GetClientRowClass(ClientDto client) =>
            clientsWithActiveAssessments.Contains(client.ClientId)
                ? "client-has-active-assessments"
                : string.Empty;

        private bool IsClientExpanded(ClientDto client) =>
            expandedClientIds.Contains(client.ClientId);

        private async Task ToggleClientBusinessesAsync(ClientDto client)
        {
            if (!expandedClientIds.Add(client.ClientId))
            {
                expandedClientIds.Remove(client.ClientId);
                return;
            }

            if (!businessesByClient.ContainsKey(client.ClientId))
                await LoadClientBusinessesAsync(client.ClientId);
        }

        private async Task LoadClientBusinessesAsync(long clientId)
        {
            if (loadingBusinessClientIds.Contains(clientId))
                return;

            loadingBusinessClientIds.Add(clientId);
            businessLoadErrors.Remove(clientId);
            await InvokeAsync(StateHasChanged);

            try
            {
                var businessRecords = (await businessGenRepository.GetByFieldAsync(
                    nameof(Business.ClientId),
                    clientId)).ToList();
                if (!businessSectorsLoaded)
                {
                    businessSectorNames = (await businessSectorRepository.GetAllAsync())
                        .Where(sector => sector.BusinessSectorId > 0)
                        .GroupBy(sector => sector.BusinessSectorId)
                        .ToDictionary(
                            group => group.Key,
                            group => group.First().BusinessSectorName);
                    businessSectorsLoaded = true;
                }

                using var indicatorConcurrency = new SemaphoreSlim(4);
                var businessRows = await Task.WhenAll(businessRecords.Select(async business =>
                {
                    await indicatorConcurrency.WaitAsync();
                    try
                    {
                        return await BuildClientBusinessRowAsync(business);
                    }
                    finally
                    {
                        indicatorConcurrency.Release();
                    }
                }));
                businessesByClient[clientId] = businessRows
                    .OrderBy(business => business.BusinessName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception exception)
            {
                Logger.LogError(exception, "Could not load businesses for client {ClientId}", clientId);
                businessLoadErrors[clientId] = "Businesses could not be loaded. Please retry.";
                _Toast!.ShowError(businessLoadErrors[clientId], sessionService!.AppTitle);
            }
            finally
            {
                loadingBusinessClientIds.Remove(clientId);
                await InvokeAsync(StateHasChanged);
            }
        }

        private async Task<ClientBusinessRow> BuildClientBusinessRowAsync(Business business)
        {
            var row = new ClientBusinessRow
            {
                BusinessId = business.BusinessId,
                BusinessCode = business.BusinessCode,
                BusinessName = business.BusinessName,
                Registered = business.IsRegistered,
                VATRegistered = business.IsVATRegistered,
                BusinessSectorName = businessSectorNames.GetValueOrDefault(
                    business.BusinessSectorId),
                Active = business.Active
            };

            var assessments = (await assessmentGenRepository.GetByFieldAsync(
                    nameof(Assessment.BusinessId),
                    business.BusinessId))
                .Where(assessment => assessment.Active)
                .ToList();
            row.HasAssessments = assessments.Count > 0;
            if (!row.HasAssessments)
                return row;

            var latestCompletedAssessment = assessments
                .Where(assessment =>
                    assessment.StatusId == AssessmentLifecycleStatus.Completed)
                .OrderByDescending(assessment =>
                    assessment.CompletedDate ?? assessment.CreatedDate)
                .ThenByDescending(assessment => assessment.AssessmentId)
                .FirstOrDefault();
            if (latestCompletedAssessment is null)
                return row;

            row.HasCompletedAssessment = true;
            row.CompletedAssessmentTooltip =
                $"Completed assessment #{latestCompletedAssessment.AssessmentId}"
                + (latestCompletedAssessment.CompletedDate is DateTime completedDate
                    ? $" on {completedDate:dd MMM yyyy}"
                    : string.Empty);

            try
            {
                var projection = await cashflowProjectionService.CalculateAsync(
                    latestCompletedAssessment);
                row.IsLastAssessmentHealthy = IsFinanciallySupportable(projection);
                row.HealthTooltip = row.IsLastAssessmentHealthy.Value
                    ? "Good — the base case is financially supportable."
                    : "Bad — the last completed assessment has risks or warnings.";
            }
            catch (Exception exception)
            {
                Logger.LogWarning(
                    exception,
                    "Could not calculate the health indicator for completed assessment {AssessmentId}",
                    latestCompletedAssessment.AssessmentId);
                row.HealthTooltip = "Health indicator unavailable for this completed assessment.";
                row.CompletedAssessmentTooltip += ". Health indicator unavailable.";
            }

            return row;
        }

        private static bool IsFinanciallySupportable(CashflowProjectionResult projection)
        {
            // Match the existing report status rule: only its supportable outcome is good.
            var summary = projection.Summary;
            if (projection.Alerts.Any(alert =>
                    alert.Severity == CashflowAlertSeverity.Critical)
                || summary.ClosingBank < 0m
                || summary.ProfitBeforeTax < 0m
                || summary.CurrentRatio is < 1m)
            {
                return false;
            }

            return !projection.Alerts.Any(alert =>
                       alert.Severity == CashflowAlertSeverity.Warning)
                   && summary.CurrentRatio is not < 1.5m;
        }

        private Task HandleTableLoadError(Exception exception)
        {
            _Toast!.ShowError(
                "Client data could not be loaded. Please retry.",
                sessionService!.AppTitle);
            return Task.CompletedTask;
        }

        // ✅ This is called when Add/Edit button is clicked
        private async Task HandleFormExecution(long extractedRecordId)
        {
            string formTitle = extractedRecordId == 0
                ? "Register Client and First Business"
                : "Modify Client Details";

            // ✅ Show the OffCanvas through the service
            // The form will be rendered in MainLayout's ZabOffCanvas
            await OffcanvasService!.ShowAsync(new CanvasRequest
            {
                Title = formTitle,
                Width = 650,
                ComponentType = typeof(ClientFormComponent),
                Parameters = new Dictionary<string, object>
                {
                    { "ClientId", extractedRecordId }
                },
                // ✅ Set callback for when form completes
                ResultCallback = async (result) => await ProcessExecutionFeedback(result)
            });
        }

        private async Task HandleBusinessFormExecutionAsync(long clientId, long businessId)
        {
            await OffcanvasService!.ShowAsync(new CanvasRequest
            {
                Title = businessId == 0 ? "Add Business" : "Modify Business",
                Width = 650,
                ComponentType = typeof(BusinessFormComponent),
                Parameters = new Dictionary<string, object>
                {
                    { "BusinessId", businessId },
                    { "ClientId", clientId }
                },
                ResultCallback = async result => await ProcessExecutionFeedback(result)
            });
        }

        private async Task DeleteSelectedClient(ClientDto targetClientDto)
        {
            var targetClient = new Client
            {
                ClientId = targetClientDto.ClientId,
                FullName = targetClientDto.Client
            };

            var success = await clientGenRepository!.DeleteAsync(targetClient);
            if (success)
            {
                _Toast!.ShowSuccess("Record discarded successfully.", sessionService!.AppTitle);
                if (clientTable is not null)
                    await clientTable.RefreshAsync();
                await OffcanvasService!.NotifySaveAsync(
                    SaveResult.SavedAndClose("Client deleted successfully."));
            }
        }

        // ✅ This is called when the form finishes (via OffcanvasService.PublishResultAsync)
        private async Task ProcessExecutionFeedback(SaveResult _result)
        {
            if (_result.RefreshGrid && clientTable is not null)
            {
                await clientTable.RefreshAndResetAsync();
                foreach (var clientId in expandedClientIds.ToArray())
                {
                    businessesByClient.Remove(clientId);
                    await LoadClientBusinessesAsync(clientId);
                }
            }

            if (_result.Success)
            {
                _Toast!.ShowSuccess(_result.Message, sessionService!.AppTitle);
            }
            else if (!_result.Cancelled)
            {
                _Toast!.ShowError(_result.Message, sessionService!.AppTitle);
            }

            StateHasChanged();
        }

        private async Task ExecutePrintFormatProcess(List<ClientDto> targetedDataset)
        {
            try
            {
                loadingStateActive = true;
                StateHasChanged();

                var PrintDataSet = targetedDataset.Select(item => new clientListPrintDto
                {
                    ClientName = item.Client,
                    Gender = item.Gender,
                    Race = item.Race,
                    Province = item.ProvinceName,
                    Mobile = item.Mobile,
                    Status = item.Active
                }).ToList();

                byte[] pdfReportBytes = await PdfService.GenerateReportDataPdfAsync(PrintDataSet, "Clients List Summary");
                string targetFileName = $"Client_List_Summary_{DateTime.Now:yyyyMMdd_HHmmss}.pdf";

                await JS.InvokeVoidAsync("ZabFileSaver.DownloadBinaryStream", targetFileName, Convert.ToBase64String(pdfReportBytes));
                _Toast!.ShowSuccess("PDF downloaded, check your downloads directory..", sessionService!.AppTitle);
            }
            catch (Exception ex)
            {
                _Toast!.ShowError($"PDF Engine error: {ex.Message}", sessionService!.AppTitle);
            }
            finally
            {
                loadingStateActive = false;
                StateHasChanged();
            }
        }

        private async Task ExecuteExcelExportProcess(List<ClientDto> targetedDataset)
        {
            try
            {
                loadingStateActive = true;

                byte[] excelBytes = await ExcelService.GenerateDataReportExcelAsync(targetedDataset, "Clients List Summary");
                string fileName = $"Client_List_Summary_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";

                await JS.InvokeVoidAsync("ZabFileSaver.DownloadBinaryStream", fileName, Convert.ToBase64String(excelBytes));
                _Toast!.ShowSuccess("Excel spreadsheet compilation completed successfully.", sessionService!.AppTitle);
            }
            catch (Exception ex)
            {
                _Toast!.ShowError($"Excel Export Aborted: {ex.Message}", sessionService!.AppTitle);
            }
            finally
            {
                loadingStateActive = false;
                StateHasChanged();
            }
        }

        private async Task ExecuteEmailDistributionProcess(List<ClientDto> targetedDataset)
        {
            try
            {
                await Task.CompletedTask;
            }
            catch (Exception ex)
            {
                _Toast!.ShowError($"Email Transmission Error: {ex.Message}", sessionService!.AppTitle);
            }
            finally
            {
                loadingStateActive = false;
                StateHasChanged();
            }
        }

        // ✅ Cleanup subscriptions
        async ValueTask IAsyncDisposable.DisposeAsync()
        {
            if (OffcanvasService != null)
            {
                OffcanvasService.OnShow -= HandleCanvasShow;
            }
        }

        private class clientListPrintDto
        {
            [DisplayName("Client Name")]
            public string? ClientName { get; set; }
            public string? IDNumber { get; set; }
            public string? Gender { get; set; }
            public string? Race { get; set; }
            public string? Mobile { get; set; }
            public string? Province { get; set; }
            public bool Status { get; set; }
        }

        private sealed class ClientBusinessRow
        {
            public long BusinessId { get; init; }
            public string? BusinessCode { get; init; }
            public string? BusinessName { get; init; }
            public string? BusinessSectorName { get; init; }
            public bool Registered { get; init; }
            public bool VATRegistered { get; init; }
            public bool Active { get; init; }
            public bool HasAssessments { get; set; }
            public bool HasCompletedAssessment { get; set; }
            public bool? IsLastAssessmentHealthy { get; set; }
            public string? CompletedAssessmentTooltip { get; set; }
            public string? HealthTooltip { get; set; }
        }
    }
}