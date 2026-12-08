using ViabilityIQ.Shared.FinancialModels;
using ViabilityIQ.Shared.DataModels;

namespace ViabilityIQ.Application.Interfaces;

public interface ICashflowProjectionService
{
    Task<CashflowProjectionResult> CalculateAsync(long assessmentId);
    Task<CashflowProjectionResult> CalculateAsync(Assessment assessment);
}
