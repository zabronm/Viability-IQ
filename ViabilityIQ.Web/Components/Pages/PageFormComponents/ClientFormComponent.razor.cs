using Microsoft.AspNetCore.Components;
using ViabilityIQ.Application.Dtos;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Infrastructure.Repositories;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages.PageFormComponents
{
    public partial class ClientFormComponent
    {
        [Inject] private IGenericDataRepository<Client>? clientRepository { get; set; }
        [Inject] private IGenericDataRepository<Business>? businessRepository { get; set; }
        [Inject] private OffCanvasStateService? OffcanvasService { get; set; } = default!;
        [Inject] private ILogger<ClientFormComponent> Logger { get; set; } = default!;

        [Parameter] public long ClientId { get; set; } = 0;

        private Client clientModel = new();
        private Business firstBusinessModel = new();
        private bool isProcessingData = false;
        private bool isRowActive = true;
        private bool firstBusinessPending;
        private string? firstBusinessValidationMessage;
        private bool showFirstBusinessSection => clientModel.ClientId == 0 || firstBusinessPending;

        protected override async Task OnParametersSetAsync()
        {
            await InitializeFormLifecycleAsync();
        }

        private async Task InitializeFormLifecycleAsync()
        {
            if (ClientId == 0)
            {
                ResetForm();
            }
            else
            {
                isProcessingData = true;
                try
                {
                    var existingRecord = await clientRepository!.GetByIdAsync(ClientId);
                    if (existingRecord != null)
                    {
                        clientModel = existingRecord;
                        isRowActive = clientModel.Active;
                        firstBusinessPending = false;
                    }
                }
                finally
                {
                    isProcessingData = false;
                }
            }
        }

        private async Task HandleFormSubmissionAsync()
        {
            isProcessingData = true;
            StateHasChanged();

            try
            {
                firstBusinessValidationMessage = null;
                if (firstBusinessPending
                    && (string.IsNullOrWhiteSpace(firstBusinessModel.BusinessName)
                        || firstBusinessModel.BusinessSectorId <= 0))
                {
                    firstBusinessValidationMessage = "Enter the first business name and select its sector.";
                    await OffcanvasService!.PublishResultAsync(
                        SaveResult.Failed(firstBusinessValidationMessage));
                    return;
                }

                clientModel.Active = isRowActive;

                if (clientModel.ClientId == 0)
                {
                    var clientSaved = await clientRepository!.SaveAsync(clientModel);
                    if (!clientSaved)
                    {
                        await OffcanvasService!.PublishResultAsync(
                            SaveResult.Failed("The client could not be saved."));
                        return;
                    }
                }

                if (firstBusinessPending)
                {
                    firstBusinessModel.ClientId = clientModel.ClientId;
                    firstBusinessModel.Active = true;
                    var businessSaved = await businessRepository!.SaveAsync(firstBusinessModel);
                    if (!businessSaved)
                    {
                        var failedResult = SaveResult.Failed(
                            "The client was saved, but the first business was not. Retry to save the business; the client will not be duplicated.");
                        failedResult.RefreshGrid = true;
                        await OffcanvasService!.PublishResultAsync(failedResult);
                        return;
                    }

                    firstBusinessPending = false;
                }

                var message = firstBusinessModel.BusinessId > 0
                    ? $"{clientModel.FullName} and {firstBusinessModel.BusinessName} registered successfully."
                    : $"{clientModel.FullName} updated successfully.";
                await OffcanvasService!.PublishResultAsync(
                    SaveResult.SavedAndClose(clientModel, message));
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Client save failed for client {ClientId}", ClientId);
                var saveResult = SaveResult.Failed(
                    clientModel.ClientId > 0 && firstBusinessPending
                        ? "The client was saved, but the first business could not be saved. Retry to save the business; the client will not be duplicated."
                        : "The client could not be saved. Please try again.");
                saveResult.RefreshGrid = clientModel.ClientId > 0;
                await OffcanvasService!.PublishResultAsync(saveResult);
            }
            finally
            {
                isProcessingData = false;
                StateHasChanged();
            }
        }

        private void ResetForm()
        {
            clientModel = new Client
            {
                FullName = string.Empty,
                IDNumber = string.Empty,
                GenderId = 0,
                RaceId = 0,
                SA_ID = false,
                Telephone = string.Empty,
                Mobile = string.Empty,
                Email = string.Empty,
                Address_Street = string.Empty,
                Address_Surburb = string.Empty,
                Address_CityTown = string.Empty,
                ProvinceId = 0,
                Address_Postal = string.Empty,
                Address_PostalCity = string.Empty,
                Address_PostalCode = string.Empty,
                Address_PostalLocation = string.Empty,
                Country = string.Empty,
                Remarks = string.Empty,
                Active = true
            };
            firstBusinessModel = new Business
            {
                Active = true
            };
            firstBusinessPending = true;
            firstBusinessValidationMessage = null;
            isRowActive = true;
        }
    }
}