using System.Data;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Infrastructure.DbFactory;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.DataModels.SecurityDataModels;
using ViabilityIQ.Shared.FinancialModels;
using ViabilityIQ.Shared.SharedModels;

namespace ViabilityIQ.Infrastructure.Repositories;

public sealed class AssessmentVersionService : IAssessmentVersionService
{
    private const int SnapshotSchemaVersion = 1;
    private const int MaximumVersionNameLength = 120;
    private const int MaximumChangeSummaryLength = 1000;

    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);

    private readonly IDbConnectionFactory _connectionFactory;
    private readonly ITenantAuthorizationService _authorization;
    private readonly ISessionService _session;
    private readonly IActivityLogWriter _activityLog;
    private readonly IGenericDataRepository<AssessmentSalesCategory> _categories;
    private readonly IGenericDataRepository<AssessmentProjectionAssumptions> _assumptions;
    private readonly IGenericDataRepository<AssessmentSales> _sales;
    private readonly IGenericDataRepository<AssessmentStock> _stock;
    private readonly IGenericDataRepository<AssessmentManufacturingMaterial> _manufacturingMaterials;
    private readonly IGenericDataRepository<AssessmentManufacturingBalances> _manufacturingBalances;
    private readonly IGenericDataRepository<AssessmentExpenses> _expenses;
    private readonly IGenericDataRepository<AssessmentLoan> _loans;
    private readonly IGenericDataRepository<AssessmentLoanRepayment> _loanRepayments;
    private readonly IGenericDataRepository<AssessmentAsset> _assets;
    private readonly IGenericDataRepository<AssessmentAssetMovement> _assetMovements;
    private readonly IGenericDataRepository<DebtorsCreditorsProfile> _workingCapitalProfiles;
    private readonly IGenericDataRepository<DebtorPaymentSchedule> _debtorPaymentSchedules;
    private readonly IGenericDataRepository<AssessmentWorkingCapitalDetail> _workingCapitalDetails;
    private readonly IGenericDataRepository<AssessmentVATTransactions> _vatTransactions;
    private readonly IGenericDataRepository<DirectorWages> _directorWages;
    private readonly IGenericDataRepository<AssessmentCashBook> _cashbook;
    private readonly IGenericDataRepository<AssessmentIncomeStatement> _incomeStatements;
    private readonly IGenericDataRepository<AssetDepreciation> _assetDepreciation;
    private readonly ICashflowProjectionService _projections;
    private readonly ILogger<AssessmentVersionService> _logger;

    public AssessmentVersionService(
        IDbConnectionFactory connectionFactory,
        ITenantAuthorizationService authorization,
        ISessionService session,
        IActivityLogWriter activityLog,
        IGenericDataRepository<AssessmentSalesCategory> categories,
        IGenericDataRepository<AssessmentProjectionAssumptions> assumptions,
        IGenericDataRepository<AssessmentSales> sales,
        IGenericDataRepository<AssessmentStock> stock,
        IGenericDataRepository<AssessmentManufacturingMaterial> manufacturingMaterials,
        IGenericDataRepository<AssessmentManufacturingBalances> manufacturingBalances,
        IGenericDataRepository<AssessmentExpenses> expenses,
        IGenericDataRepository<AssessmentLoan> loans,
        IGenericDataRepository<AssessmentLoanRepayment> loanRepayments,
        IGenericDataRepository<AssessmentAsset> assets,
        IGenericDataRepository<AssessmentAssetMovement> assetMovements,
        IGenericDataRepository<DebtorsCreditorsProfile> workingCapitalProfiles,
        IGenericDataRepository<DebtorPaymentSchedule> debtorPaymentSchedules,
        IGenericDataRepository<AssessmentWorkingCapitalDetail> workingCapitalDetails,
        IGenericDataRepository<AssessmentVATTransactions> vatTransactions,
        IGenericDataRepository<DirectorWages> directorWages,
        IGenericDataRepository<AssessmentCashBook> cashbook,
        IGenericDataRepository<AssessmentIncomeStatement> incomeStatements,
        IGenericDataRepository<AssetDepreciation> assetDepreciation,
        ICashflowProjectionService projections,
        ILogger<AssessmentVersionService> logger)
    {
        _connectionFactory = connectionFactory;
        _authorization = authorization;
        _session = session;
        _activityLog = activityLog;
        _categories = categories;
        _assumptions = assumptions;
        _sales = sales;
        _stock = stock;
        _manufacturingMaterials = manufacturingMaterials;
        _manufacturingBalances = manufacturingBalances;
        _expenses = expenses;
        _loans = loans;
        _loanRepayments = loanRepayments;
        _assets = assets;
        _assetMovements = assetMovements;
        _workingCapitalProfiles = workingCapitalProfiles;
        _debtorPaymentSchedules = debtorPaymentSchedules;
        _workingCapitalDetails = workingCapitalDetails;
        _vatTransactions = vatTransactions;
        _directorWages = directorWages;
        _cashbook = cashbook;
        _incomeStatements = incomeStatements;
        _assetDepreciation = assetDepreciation;
        _projections = projections;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AssessmentVersionHistoryItem>> GetHistoryAsync(
        long assessmentId,
        CancellationToken cancellationToken = default)
    {
        await _authorization.EnsureCanAccessAssessmentAsync(
            assessmentId, TenantRecordAccess.Read, cancellationToken);

        using var connection = _connectionFactory.CreateConnection();
        var versions = await connection.QueryAsync<AssessmentVersionHistoryItem>(
            new CommandDefinition(
                """
                SELECT AssessmentVersionId, AssessmentId, VersionNumber, VersionName,
                       ChangeSummary, CaptureType, SnapshotSchemaVersion, CreatedDate, CreatedBy
                FROM dbo.tblAssessmentVersions
                WHERE AssessmentId = @AssessmentId
                  AND TenantId = @TenantId
                ORDER BY VersionNumber DESC;
                """,
                new { AssessmentId = assessmentId, _session.TenantId },
                cancellationToken: cancellationToken));

        return versions.AsList();
    }

    public Task<AssessmentVersionHistoryItem> CreateCheckpointAsync(
        long assessmentId,
        string versionName,
        string? changeSummary,
        CancellationToken cancellationToken = default)
    {
        var normalizedName = ValidateText(
            versionName, MaximumVersionNameLength, nameof(versionName));
        var normalizedSummary = string.IsNullOrWhiteSpace(changeSummary)
            ? null
            : ValidateText(changeSummary, MaximumChangeSummaryLength, nameof(changeSummary));

        return CreateVersionAsync(
            assessmentId,
            normalizedName,
            normalizedSummary,
            "Checkpoint",
            completeAssessment: false,
            cancellationToken);
    }

    public Task<AssessmentVersionHistoryItem> CompleteAndCaptureAsync(
        long assessmentId,
        CancellationToken cancellationToken = default) =>
        CreateVersionAsync(
            assessmentId,
            "Completed assessment",
            "Automatically captured when the assessment was marked complete.",
            "Completion",
            completeAssessment: true,
            cancellationToken);

    public async Task<AssessmentVersionComparison> CompareAsync(
        long assessmentId,
        long baselineVersionId,
        long comparisonVersionId,
        CancellationToken cancellationToken = default)
    {
        if (baselineVersionId <= 0 || comparisonVersionId <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(baselineVersionId), "Select two valid assessment versions.");
        }

        if (baselineVersionId == comparisonVersionId)
        {
            throw new ArgumentException("Choose two different assessment versions.");
        }

        await _authorization.EnsureCanAccessAssessmentAsync(
            assessmentId, TenantRecordAccess.Read, cancellationToken);

        using var connection = _connectionFactory.CreateConnection();
        var versions = (await connection.QueryAsync<StoredAssessmentVersion>(
            new CommandDefinition(
                """
                SELECT AssessmentVersionId, AssessmentId, VersionNumber, VersionName,
                       ChangeSummary, CaptureType, SnapshotSchemaVersion, CreatedDate,
                       CreatedBy, ProjectionSnapshotJson
                FROM dbo.tblAssessmentVersions
                WHERE AssessmentId = @AssessmentId
                  AND TenantId = @TenantId
                  AND AssessmentVersionId IN (@BaselineVersionId, @ComparisonVersionId);
                """,
                new
                {
                    AssessmentId = assessmentId,
                    _session.TenantId,
                    BaselineVersionId = baselineVersionId,
                    ComparisonVersionId = comparisonVersionId
                },
                cancellationToken: cancellationToken))).ToDictionary(
                    version => version.AssessmentVersionId);

        if (!versions.TryGetValue(baselineVersionId, out var baseline)
            || !versions.TryGetValue(comparisonVersionId, out var comparison))
        {
            throw new KeyNotFoundException(
                "One or both selected versions do not belong to this assessment.");
        }

        var baselineProjection = DeserializeProjection(baseline);
        var comparisonProjection = DeserializeProjection(comparison);
        var summaryMetrics = BuildSummaryMetrics(
            baselineProjection.Summary,
            comparisonProjection.Summary);
        var baselineMonths = baselineProjection.Months.ToDictionary(month => month.MonthNumber);
        var comparisonMonths = comparisonProjection.Months.ToDictionary(month => month.MonthNumber);
        var monthlyMetrics = Enumerable.Range(1, 12)
            .Select(monthNumber =>
            {
                if (!baselineMonths.TryGetValue(monthNumber, out var baselineMonth)
                    || !comparisonMonths.TryGetValue(monthNumber, out var comparisonMonth))
                {
                    throw new InvalidOperationException(
                        "A saved projection does not contain all 12 months.");
                }

                return new AssessmentVersionMonthlyComparison(
                    monthNumber,
                    baselineMonth.Revenue,
                    comparisonMonth.Revenue,
                    baselineMonth.ProfitBeforeTax,
                    comparisonMonth.ProfitBeforeTax,
                    baselineMonth.ClosingBank,
                    comparisonMonth.ClosingBank,
                    baselineMonth.ClosingLoanBalance,
                    comparisonMonth.ClosingLoanBalance);
            })
            .ToArray();

        return new AssessmentVersionComparison
        {
            Baseline = ToHistoryItem(baseline),
            Comparison = ToHistoryItem(comparison),
            SummaryMetrics = summaryMetrics,
            MonthlyMetrics = monthlyMetrics
        };
    }

    private async Task<AssessmentVersionHistoryItem> CreateVersionAsync(
        long assessmentId,
        string versionName,
        string? changeSummary,
        string captureType,
        bool completeAssessment,
        CancellationToken cancellationToken)
    {
        if (assessmentId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(assessmentId));
        }

        await _authorization.EnsureCanAccessAssessmentAsync(
            assessmentId, TenantRecordAccess.Write, cancellationToken);

        using var connection = _connectionFactory.CreateConnection();
        if (connection.State != ConnectionState.Open)
        {
            connection.Open();
        }

        using var transaction = connection.BeginTransaction(IsolationLevel.Serializable);
        try
        {
            var assessment = await connection.QuerySingleOrDefaultAsync<Assessment>(
                new CommandDefinition(
                    """
                    SELECT *
                    FROM dbo.tblAssessments WITH (UPDLOCK, HOLDLOCK)
                    WHERE AssessmentId = @AssessmentId
                      AND TenantId = @TenantId;
                    """,
                    new { AssessmentId = assessmentId, _session.TenantId },
                    transaction,
                    cancellationToken: cancellationToken));

            if (assessment is null)
            {
                throw new KeyNotFoundException("The selected assessment could not be found.");
            }

            if (completeAssessment && assessment.StatusId != AssessmentLifecycleStatus.ReadyForReview)
            {
                throw new InvalidOperationException(
                    "Only an assessment that is ready for review can be completed.");
            }

            if (!completeAssessment && assessment.StatusId == AssessmentLifecycleStatus.Completed)
            {
                throw new InvalidOperationException(
                    "Re-open the completed assessment before creating a checkpoint.");
            }
            if (!completeAssessment && assessment.StatusId == AssessmentLifecycleStatus.Archived)
            {
                throw new InvalidOperationException(
                    "Archived assessments cannot create checkpoints.");
            }

            var projection = await _projections.CalculateAsync(assessment);
            projection.IsFrozenSnapshot = true;
            projection.IsLegacyCompletedProjection = false;
            var inputSnapshotJson = await SerializeInputSnapshotAsync(assessment);
            var projectionSnapshotJson = JsonSerializer.Serialize(projection, JsonOptions);
            var createdDate = DateTime.UtcNow;
            var versionId = await InsertVersionAsync(
                connection,
                transaction,
                assessmentId,
                versionName,
                changeSummary,
                captureType,
                inputSnapshotJson,
                projectionSnapshotJson,
                createdDate,
                cancellationToken);

            if (completeAssessment)
            {
                var updated = await connection.ExecuteAsync(
                    new CommandDefinition(
                        """
                        UPDATE dbo.tblAssessments
                        SET StatusId = @CompletedStatusId,
                            ModifiedDate = @ModifiedDate,
                            ModifiedBy = @ModifiedBy,
                            CompletedDate = @ModifiedDate,
                            CompletedBy = @ModifiedBy,
                            CompletedProjectionSnapshotJson = @ProjectionSnapshotJson
                        WHERE AssessmentId = @AssessmentId
                          AND TenantId = @TenantId
                          AND StatusId = @ReadyForReviewStatusId;
                        """,
                        new
                        {
                            CompletedStatusId = AssessmentLifecycleStatus.Completed,
                            ReadyForReviewStatusId = AssessmentLifecycleStatus.ReadyForReview,
                            ModifiedDate = createdDate,
                            ModifiedBy = _session.UserId,
                            ProjectionSnapshotJson = projectionSnapshotJson,
                            AssessmentId = assessmentId,
                            _session.TenantId
                        },
                        transaction,
                        cancellationToken: cancellationToken));

                if (updated != 1)
                {
                    throw new InvalidOperationException(
                        "The assessment changed while it was being completed. Refresh and try again.");
                }
            }

            var versionNumber = await GetVersionNumberAsync(
                connection, transaction, versionId, cancellationToken);
            await _activityLog.RecordAsync(
                new ActivityLogWriteRequest
                {
                    Action = ActivityAction.Create,
                    EntityType = "AssessmentVersion",
                    EntityId = versionId,
                    EntityName = versionName,
                    AssessmentId = assessmentId,
                    AssessmentName = assessment.CaseNumber,
                    Module = "Assessment History",
                    Page = $"/assessment/history/{assessmentId}",
                    Remarks = changeSummary,
                    UserId = _session.UserId,
                    ActorName = _session.UserName,
                    Metadata = new
                    {
                        VersionNumber = versionNumber,
                        CaptureType = captureType
                    }
                },
                connection,
                transaction,
                cancellationToken);

            transaction.Commit();

            _logger.LogInformation(
                "Created assessment version {VersionNumber} for assessment {AssessmentId} ({CaptureType})",
                versionNumber,
                assessmentId,
                captureType);

            return new AssessmentVersionHistoryItem(
                versionId,
                assessmentId,
                versionNumber,
                versionName,
                changeSummary,
                captureType,
                SnapshotSchemaVersion,
                createdDate,
                _session.UserId);
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private async Task<string> SerializeInputSnapshotAsync(Assessment assessment)
    {
        var categoriesTask = _categories.GetByFieldAsync(nameof(AssessmentSalesCategory.AssessmentId), assessment.AssessmentId);
        var assumptionsTask = _assumptions.GetByFieldAsync(nameof(AssessmentProjectionAssumptions.AssessmentId), assessment.AssessmentId);
        var salesTask = _sales.GetByFieldAsync(nameof(AssessmentSales.AssessmentId), assessment.AssessmentId);
        var stockTask = _stock.GetByFieldAsync(nameof(AssessmentStock.AssessmentId), assessment.AssessmentId);
        var manufacturingMaterialsTask = _manufacturingMaterials.GetByFieldAsync(nameof(AssessmentManufacturingMaterial.AssessmentId), assessment.AssessmentId);
        var manufacturingBalancesTask = _manufacturingBalances.GetByFieldAsync(nameof(AssessmentManufacturingBalances.AssessmentId), assessment.AssessmentId);
        var expensesTask = _expenses.GetByFieldAsync(nameof(AssessmentExpenses.AssessmentId), assessment.AssessmentId);
        var loansTask = _loans.GetByFieldAsync(nameof(AssessmentLoan.AssessmentId), assessment.AssessmentId);
        var loanRepaymentsTask = _loanRepayments.GetByFieldAsync(nameof(AssessmentLoanRepayment.AssessmentId), assessment.AssessmentId);
        var assetsTask = _assets.GetByFieldAsync(nameof(AssessmentAsset.AssessmentId), assessment.AssessmentId);
        var assetMovementsTask = _assetMovements.GetByFieldAsync(nameof(AssessmentAssetMovement.AssessmentId), assessment.AssessmentId);
        var workingCapitalProfilesTask = _workingCapitalProfiles.GetByFieldAsync(nameof(DebtorsCreditorsProfile.AssessmentId), assessment.AssessmentId);
        var debtorPaymentSchedulesTask = _debtorPaymentSchedules.GetByFieldAsync(nameof(DebtorPaymentSchedule.AssessmentId), assessment.AssessmentId);
        var workingCapitalDetailsTask = _workingCapitalDetails.GetByFieldAsync(nameof(AssessmentWorkingCapitalDetail.AssessmentId), assessment.AssessmentId);
        var vatTransactionsTask = _vatTransactions.GetByFieldAsync(nameof(AssessmentVATTransactions.AssessmentId), assessment.AssessmentId);
        var directorWagesTask = _directorWages.GetByFieldAsync(nameof(DirectorWages.AssessmentId), assessment.AssessmentId);
        var cashbookTask = _cashbook.GetByFieldAsync(nameof(AssessmentCashBook.AssessmentId), assessment.AssessmentId);
        var incomeStatementsTask = _incomeStatements.GetByFieldAsync(nameof(AssessmentIncomeStatement.AssessmentId), assessment.AssessmentId);
        var assetDepreciationTask = _assetDepreciation.GetByFieldAsync(nameof(AssetDepreciation.AssessmentId), assessment.AssessmentId);

        await Task.WhenAll(
            categoriesTask, assumptionsTask, salesTask, stockTask,
            manufacturingMaterialsTask, manufacturingBalancesTask, expensesTask,
            loansTask, loanRepaymentsTask, assetsTask, assetMovementsTask,
            workingCapitalProfilesTask, debtorPaymentSchedulesTask,
            workingCapitalDetailsTask, vatTransactionsTask, directorWagesTask,
            cashbookTask, incomeStatementsTask, assetDepreciationTask);

        return JsonSerializer.Serialize(new
        {
            SchemaVersion = SnapshotSchemaVersion,
            CapturedAtUtc = DateTime.UtcNow,
            Assessment = assessment,
            SalesCategories = await categoriesTask,
            ProjectionAssumptions = await assumptionsTask,
            Sales = await salesTask,
            Stock = await stockTask,
            ManufacturingMaterials = await manufacturingMaterialsTask,
            ManufacturingBalances = await manufacturingBalancesTask,
            Expenses = await expensesTask,
            Loans = await loansTask,
            LoanRepayments = await loanRepaymentsTask,
            Assets = await assetsTask,
            AssetMovements = await assetMovementsTask,
            WorkingCapitalProfiles = await workingCapitalProfilesTask,
            DebtorPaymentSchedules = await debtorPaymentSchedulesTask,
            WorkingCapitalDetails = await workingCapitalDetailsTask,
            VatTransactions = await vatTransactionsTask,
            DirectorWages = await directorWagesTask,
            Cashbook = await cashbookTask,
            IncomeStatements = await incomeStatementsTask,
            AssetDepreciation = await assetDepreciationTask
        }, JsonOptions);
    }

    private async Task<long> InsertVersionAsync(
        IDbConnection connection,
        IDbTransaction transaction,
        long assessmentId,
        string versionName,
        string? changeSummary,
        string captureType,
        string inputSnapshotJson,
        string projectionSnapshotJson,
        DateTime createdDate,
        CancellationToken cancellationToken)
    {
        var versionNumber = await connection.QuerySingleAsync<int>(
            new CommandDefinition(
                """
                SELECT ISNULL(MAX(VersionNumber), 0) + 1
                FROM dbo.tblAssessmentVersions WITH (UPDLOCK, HOLDLOCK)
                WHERE AssessmentId = @AssessmentId;
                """,
                new { AssessmentId = assessmentId },
                transaction,
                cancellationToken: cancellationToken));

        return await connection.QuerySingleAsync<long>(
            new CommandDefinition(
                """
                INSERT INTO dbo.tblAssessmentVersions
                    (TenantId, AssessmentId, VersionNumber, VersionName, ChangeSummary,
                     CaptureType, SnapshotSchemaVersion, InputSnapshotJson,
                     ProjectionSnapshotJson, CreatedDate, CreatedBy)
                OUTPUT INSERTED.AssessmentVersionId
                VALUES
                    (@TenantId, @AssessmentId, @VersionNumber, @VersionName, @ChangeSummary,
                     @CaptureType, @SnapshotSchemaVersion, @InputSnapshotJson,
                     @ProjectionSnapshotJson, @CreatedDate, @CreatedBy);
                """,
                new
                {
                    _session.TenantId,
                    AssessmentId = assessmentId,
                    VersionNumber = versionNumber,
                    VersionName = versionName,
                    ChangeSummary = changeSummary,
                    CaptureType = captureType,
                    SnapshotSchemaVersion,
                    InputSnapshotJson = inputSnapshotJson,
                    ProjectionSnapshotJson = projectionSnapshotJson,
                    CreatedDate = createdDate,
                    CreatedBy = _session.UserId
                },
                transaction,
                cancellationToken: cancellationToken));
    }

    private static async Task<int> GetVersionNumberAsync(
        IDbConnection connection,
        IDbTransaction transaction,
        long versionId,
        CancellationToken cancellationToken) =>
        await connection.QuerySingleAsync<int>(
            new CommandDefinition(
                """
                SELECT VersionNumber
                FROM dbo.tblAssessmentVersions
                WHERE AssessmentVersionId = @VersionId;
                """,
                new { VersionId = versionId },
                transaction,
                cancellationToken: cancellationToken));

    private static CashflowProjectionResult DeserializeProjection(
        StoredAssessmentVersion version)
    {
        var projection = JsonSerializer.Deserialize<CashflowProjectionResult>(
            version.ProjectionSnapshotJson,
            JsonOptions)
            ?? throw new InvalidOperationException(
                $"Assessment version {version.VersionNumber} has an unreadable projection.");
        if (projection.AssessmentId != version.AssessmentId)
        {
            throw new InvalidOperationException(
                $"Assessment version {version.VersionNumber} contains a projection for another assessment.");
        }

        return projection;
    }

    private static IReadOnlyList<AssessmentVersionMetricComparison> BuildSummaryMetrics(
        CashflowProjectionSummary baseline,
        CashflowProjectionSummary comparison) =>
    [
        new("Revenue", baseline.Revenue, comparison.Revenue),
        new("Cost of goods sold", baseline.CostOfGoodsSold, comparison.CostOfGoodsSold),
        new("Gross profit", baseline.GrossProfit, comparison.GrossProfit),
        new("Operating expenses", baseline.OperatingExpenses, comparison.OperatingExpenses),
        new("EBITDA", baseline.EBITDA, comparison.EBITDA),
        new("Profit before tax", baseline.ProfitBeforeTax, comparison.ProfitBeforeTax),
        new("Net cashflow", baseline.NetCashflow, comparison.NetCashflow),
        new("Minimum closing bank", baseline.MinimumClosingBank, comparison.MinimumClosingBank),
        new("Closing debtors", baseline.ClosingDebtors, comparison.ClosingDebtors),
        new("Closing creditors", baseline.ClosingCreditors, comparison.ClosingCreditors),
        new("Closing stock", baseline.ClosingStock, comparison.ClosingStock),
        new("Closing fixed assets", baseline.ClosingFixedAssets, comparison.ClosingFixedAssets),
        new("Closing loan balance", baseline.ClosingLoanBalance, comparison.ClosingLoanBalance),
        new("Total assets", baseline.TotalAssets, comparison.TotalAssets),
        new("Current liabilities", baseline.CurrentLiabilities, comparison.CurrentLiabilities)
    ];

    private static AssessmentVersionHistoryItem ToHistoryItem(StoredAssessmentVersion version) =>
        new(
            version.AssessmentVersionId,
            version.AssessmentId,
            version.VersionNumber,
            version.VersionName,
            version.ChangeSummary,
            version.CaptureType,
            version.SnapshotSchemaVersion,
            version.CreatedDate,
            version.CreatedBy);

    private static string ValidateText(string value, int maximumLength, string parameterName)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new ArgumentException("A value is required.", parameterName);
        }

        if (normalized.Length > maximumLength)
        {
            throw new ArgumentException(
                $"The value cannot exceed {maximumLength} characters.",
                parameterName);
        }

        return normalized;
    }

    private sealed class StoredAssessmentVersion
    {
        public long AssessmentVersionId { get; set; }
        public long AssessmentId { get; set; }
        public int VersionNumber { get; set; }
        public string VersionName { get; set; } = string.Empty;
        public string? ChangeSummary { get; set; }
        public string CaptureType { get; set; } = string.Empty;
        public int SnapshotSchemaVersion { get; set; }
        public DateTime CreatedDate { get; set; }
        public long CreatedBy { get; set; }
        public string ProjectionSnapshotJson { get; set; } = string.Empty;
    }
}
