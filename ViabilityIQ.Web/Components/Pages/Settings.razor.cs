using Microsoft.AspNetCore.Components;
using ViabilityIQ.Web.Components.CommonComponents;
using ViabilityIQ.Web.Components.Pages.PageFormComponents;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages
{
    public partial class Settings
    {
        [Inject] private OffCanvasStateService OffCanvasService { get; set; } = default!;

        //---------------------------------------------------------
        // Alert
        //---------------------------------------------------------
        private ViqAlertComponent.AlertSeverity AlertSeverity = ViqAlertComponent.AlertSeverity.Success;
        private string AlertHeading = "Global Settings";
        private string AlertMessage = "Setup all base GLOBAL master data that will be assumed and/or inherited by the assessments.";

        private Task OpenMasterDataImportAsync() =>
            OffCanvasService.ShowAsync(new CanvasRequest
            {
                Title = "Import Master Data",
                Width = 1000,
                ComponentType = typeof(MasterDataImportComponent)
            });
    }
}
