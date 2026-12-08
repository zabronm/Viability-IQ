using ViabilityIQ.Shared.FinancialModels;
using ViabilityIQ.Shared.DataModels;

namespace ViabilityIQ.Application.Interfaces;

public interface IAccountsProjectionService
{
    Task<AccountsProjectionResult> CalculateAsync(long assessmentId);
    Task<AccountsProjectionResult> CalculateAsync(Assessment assessment);
}
