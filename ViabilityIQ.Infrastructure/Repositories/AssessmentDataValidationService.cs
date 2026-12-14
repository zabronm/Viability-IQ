using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Shared.DataModels.SecurityDataModels;

namespace ViabilityIQ.Infrastructure.Repositories
{
    public class AssessmentDataValidationService: IAssessmentDataValidationService
    {
        private readonly MasterDataService _masterDataService;
        private readonly ITenantAuthorizationService _tenantAuthorizationService;
        private readonly IGenericDataRepository<Assessment> _assessmentRepository;
        private readonly IGenericDataRepository<AssessmentStock> _stockRepository;
        private readonly IGenericDataRepository<AssessmentManufacturingMaterial> _manufacturingMaterialRepository;
        private readonly IGenericDataRepository<AssessmentManufacturingBalances> _manufacturingBalancesRepository;


        // ====================================================
        // ✅ STEP 1: Define the mapping dictionary HERE
        // ====================================================
        private readonly Dictionary<string, string> _dataTypeTableMapping = new()
        {
            { "Assets", "tblAssessmentAssets" },
            { "Expenses", "tblAssessmentExpenses" },
            { "Sales", "tblAssessmentSales" },
            { "Stock", "tblAssessmentStock" },
            { "Reports", "tblSystemReports" },
            { "Reviews", "tblAssessmentReviews" },
            { "DebtorsCreditors", "tblAssessmentDebtorsCreditorsProfile" },
            { "Loans", "tblAssessmentLoan" }
        };


        // ====================================================
        // Constructor
        // ====================================================
        public AssessmentDataValidationService(
            MasterDataService masterDataService,
            ITenantAuthorizationService tenantAuthorizationService,
            IGenericDataRepository<Assessment> assessmentRepository,
            IGenericDataRepository<AssessmentStock> stockRepository,
            IGenericDataRepository<AssessmentManufacturingMaterial> manufacturingMaterialRepository,
            IGenericDataRepository<AssessmentManufacturingBalances> manufacturingBalancesRepository)
        {
            _masterDataService = masterDataService ?? throw new ArgumentNullException(nameof(masterDataService));
            _tenantAuthorizationService = tenantAuthorizationService
                ?? throw new ArgumentNullException(nameof(tenantAuthorizationService));
            _assessmentRepository = assessmentRepository
                ?? throw new ArgumentNullException(nameof(assessmentRepository));
            _stockRepository = stockRepository
                ?? throw new ArgumentNullException(nameof(stockRepository));
            _manufacturingMaterialRepository = manufacturingMaterialRepository
                ?? throw new ArgumentNullException(nameof(manufacturingMaterialRepository));
            _manufacturingBalancesRepository = manufacturingBalancesRepository
                ?? throw new ArgumentNullException(nameof(manufacturingBalancesRepository));
        }


        // ====================================================
        // ✅ STEP 2: Use the mapping HERE
        // ====================================================
        public async Task<int> GetDataTypeCountAsync(long assessmentId, string dataType)
        {
            await _tenantAuthorizationService.EnsureCanAccessAssessmentAsync(
                assessmentId, TenantRecordAccess.Read);
            // This method USES the dictionary defined above
            string tableName = MapDataTypeToTableName(dataType);  // ← Calls the method below

            return await _masterDataService.CountAsync(
                tableName: tableName,  // ← Uses the result
                keyField: "AssessmentId",
                keyValue: assessmentId
            );
        }


        // ====================================================
        // ✅ STEP 3: The method that USES the dictionary
        // ====================================================
        public string MapDataTypeToTableName(string dataType)
        {
            // This method looks up the dataType in the dictionary
            if (_dataTypeTableMapping.TryGetValue(dataType, out var tableName))
                return tableName;

            throw new ArgumentException(
                $"Unknown data type: '{dataType}'",
                nameof(dataType));
        }



        public async Task<AssessmentDataStatus> ValidateAssessmentDataAsync(long assessmentId)
        {
            var assessment = await _assessmentRepository.GetByIdAsync(assessmentId)
                ?? throw new InvalidOperationException($"Assessment {assessmentId} was not found.");
            var hasStock = assessment.AssessmentModeId == (int)AssessmentMode.Manufacturing
                ? await HasManufacturingStockDataAsync(assessmentId)
                : await HasStockDataAsync(assessmentId);

            return new AssessmentDataStatus
            {
                AssessmentId = assessmentId,
                HasAssets = await DataTypeExistsAsync(assessmentId, "Assets"),
                HasExpenses = await DataTypeExistsAsync(assessmentId, "Expenses"),
                HasSales = await DataTypeExistsAsync(assessmentId, "Sales"),
                HasStock = hasStock,
                HasReports = await DataTypeExistsAsync(assessmentId, "Reports"),
                HasReviews = await DataTypeExistsAsync(assessmentId, "Reviews"),
                HasDebtorsCreditors = await DataTypeExistsAsync(assessmentId, "DebtorsCreditors"),
                HasLoans = await DataTypeExistsAsync(assessmentId, "Loans")
            };
        }


        public async Task<bool> DataTypeExistsAsync(long assessmentId, string dataType)
        {
            int count = await GetDataTypeCountAsync(assessmentId, dataType);
            return count > 0;
        }

        private async Task<bool> HasStockDataAsync(long assessmentId)
        {
            var stockItems = await _stockRepository.GetByFieldAsync("AssessmentId", assessmentId);
            return stockItems.Any(item =>
                item.Active
                && (item.OpeningBalance != 0
                    || item.StandardUnitCost != 0
                    || item.SameMonthlyAmount != 0
                    || item.MonthlyValues.Any(value => value != 0)
                    || item.MonthlyClosingStockValues.Any(value => value.GetValueOrDefault() != 0)
                    || item.MonthlyProductionUnits.Any(value => value != 0)));
        }

        private async Task<bool> HasManufacturingStockDataAsync(long assessmentId)
        {
            var materials = await _manufacturingMaterialRepository.GetByFieldAsync(
                "AssessmentId", assessmentId);
            if (materials.Any(item =>
                    item.Active
                    && (item.OpeningQuantity != 0
                        || item.OpeningValue != 0
                        || item.TotalNoVAT != 0
                        || item.TotalWithVAT != 0
                        || item.MonthlyPurchaseQuantities.Any(value => value != 0)
                        || item.MonthlyPurchaseValues.Any(value => value != 0)
                        || item.MonthlyClosingQuantities.Any(value => value != 0))))
            {
                return true;
            }

            var balances = await _manufacturingBalancesRepository.GetByFieldAsync(
                "AssessmentId", assessmentId);
            return balances.Any(item =>
                item.Active
                && (item.OpeningWorkInProgress != 0
                    || item.OpeningFinishedGoods != 0
                    || item.MonthlyClosingWorkInProgress.Any(value => value != 0)
                    || item.MonthlyClosingFinishedGoods.Any(value => value != 0)));
        }

        
    }
}
