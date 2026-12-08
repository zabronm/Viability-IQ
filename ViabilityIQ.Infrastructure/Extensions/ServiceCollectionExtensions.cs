using Microsoft.Extensions.DependencyInjection;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Application.Interfaces.HomePageInterfaces;
using ViabilityIQ.Application.Interfaces.IdentityInterfaces;
using ViabilityIQ.Infrastructure.DbFactory;
using ViabilityIQ.Infrastructure.Reporting;
using ViabilityIQ.Infrastructure.Repositories;
using ViabilityIQ.Infrastructure.Repositories.HomePageRepositories;

namespace ViabilityIQ.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddScoped<IDbConnectionFactory, DbConnectionFactory>();
        services.AddScoped<IActivityLogWriter, ActivityLogWriter>();
        services.AddScoped<MasterDataService>();
        services.AddScoped<IOperationalReferenceService, OperationalReferenceService>();

        //=========== REPORTING AND EMAIL SERVICES ===========
        services.AddScoped<IExcelEPPlusExportService, ExcelEPPlusExportService>();
        services.AddScoped<IEmailReportingService, EmailReportingService>();
        services.AddScoped<IPdfExportService, PdfExportService>();
        services.AddScoped<IOperationalReportsService, OperationalReportsService>();

        //=========== GENERIC DATA HANDLING REPOSITORIES ===========
        services.AddScoped(typeof(IGenericDataRepository<>), typeof(GenericDataRepository<>));
        services.AddScoped(typeof(IReadOnlyRepository<,>), typeof(ReadOnlyRepository<,>));

        //=========== CASH FLOW REPOSITORIES ===========
        services.AddScoped<ICashflowRepository, CashflowRepository>();
        services.AddScoped<IDebtorsCreditorsRepository, DebtorsCreditorsRepository>();
        services.AddScoped<IAssetRepository, AssetRepository>();
        services.AddScoped<IVatAdjustmentRepository, VatAdjustmentRepository>();

        //=========== ACTIVITY LOG REPOSITORIES ===========
        services.AddScoped<IActivityLogRepository, ActivityLogRepository>();
        services.AddScoped<IActivityLogWriter, ActivityLogWriter>();

        services.AddScoped<IAnnouncementRepository, AnnouncementRepository>();
        services.AddScoped<IKPIRepository, KPIRepository>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<IAssessmentRepository, AssessmentRepository>();
        services.AddScoped<IInsightsRepository, InsightsRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<ITenantService, TenantService>();
        services.AddScoped<ITenantAuthorizationService, TenantAuthorizationService>();

        services.AddScoped<IDDLookupService, DDLookupService>();
        services.AddScoped<IAssessmentDataValidationService, AssessmentDataValidationService>();

        services.AddScoped<IAlertDismissalService, AlertDismissalService>();
        services.AddScoped<IExportService, ExportService>();
        services.AddScoped<IDashboardDataService, DashboardDataService>();
        services.AddScoped<INotificationItemRepository, NotificationItemRepository>();

        //=========== USER SUPPORT ===========
        services.AddScoped<ISupportService, SupportService>();

        //=========== LEAD SUBMISSION REPOSITORY ===========
        services.AddScoped<ILeadRepository, LeadRepository>();
        services.AddScoped<IContactService, ContactService>();

        //=========== 
        services.AddScoped<IAssessmentReadinessService, AssessmentReadinessService>();
        services.AddScoped<IAssessmentBudgetService, AssessmentBudgetService>();
        services.AddScoped<IAssessmentVersionService, AssessmentVersionService>();

        return services;
    }
}
