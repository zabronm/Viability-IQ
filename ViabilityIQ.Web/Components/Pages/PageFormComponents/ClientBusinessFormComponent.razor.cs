using Microsoft.AspNetCore.Components;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages.PageFormComponents;

public partial class ClientBusinessFormComponent
{
    [Inject] private IGenericDataRepository<Client> ClientRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<Business> BusinessRepository { get; set; } = default!;
    [Inject] private OffCanvasStateService OffcanvasService { get; set; } = default!;
    [Inject] private ILogger<ClientBusinessFormComponent> Logger { get; set; } = default!;

    private Client clientModel = new() { Active = true };
    private Business businessModel = new() { Active = true };
    private bool isProcessing;
    private string? formError;

    private async Task SaveAsync()
    {
        formError = null;
        if (clientModel.ClientTypeId <= 0)
        {
            formError = "Select a client type before saving.";
            return;
        }
        if (businessModel.BusinessSectorId <= 0)
        {
            formError = "Select a business sector before saving.";
            return;
        }
        if (string.IsNullOrWhiteSpace(businessModel.BusinessName))
        {
            formError = "Enter a business name before saving.";
            return;
        }

        isProcessing = true;
        try
        {
            if (!await ClientRepository.SaveAsync(clientModel) || clientModel.ClientId <= 0)
            {
                formError = "The client could not be saved. Please review the details and try again.";
                await PublishFailureAsync(formError);
                return;
            }

            businessModel.ClientId = clientModel.ClientId;
            if (!await BusinessRepository.SaveAsync(businessModel) || businessModel.BusinessId <= 0)
            {
                formError =
                    $"{clientModel.FullName} was saved, but the business was not. Retry to finish without creating a duplicate client.";
                await PublishFailureAsync(formError);
                return;
            }

            await OffcanvasService.PublishResultAsync(
                SaveResult.SavedAndClose(
                    businessModel,
                    $"{clientModel.FullName} and {businessModel.BusinessName} were registered successfully."));
        }
        catch (Exception exception)
        {
            Logger.LogError(
                exception,
                "Unable to save the client and first business for client {ClientId}.",
                clientModel.ClientId);
            formError = clientModel.ClientId > 0
                ? $"{clientModel.FullName} was saved, but the business could not be saved. Retry to finish without creating a duplicate client."
                : "The client and business could not be saved. Please try again.";
            await PublishFailureAsync(formError);
        }
        finally
        {
            isProcessing = false;
        }
    }

    private Task PublishFailureAsync(string message) =>
        OffcanvasService.PublishResultAsync(new SaveResult
        {
            Success = false,
            ClosePanel = false,
            Message = message
        });
}
