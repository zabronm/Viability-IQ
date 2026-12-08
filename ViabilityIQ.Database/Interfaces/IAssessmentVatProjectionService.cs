using ViabilityIQ.Shared.FinancialModels;
using ViabilityIQ.Shared.DataModels;

namespace ViabilityIQ.Application.Interfaces;

public interface IAssessmentVatProjectionService
{
    Task<IReadOnlyList<MonthlyVatProjection>> CalculateAsync(long assessmentId);
    Task<IReadOnlyList<MonthlyVatProjection>> CalculateAsync(Assessment assessment);
}
