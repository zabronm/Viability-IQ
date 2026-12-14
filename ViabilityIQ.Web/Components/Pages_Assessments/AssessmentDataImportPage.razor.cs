using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Logging;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages_Assessments;

public partial class AssessmentDataImportPage
{
    private const long MaximumUploadBytes = 10 * 1024 * 1024;
    private const int MaximumExpenseDescriptionLength = 500;
    private const string Sales = "Sales";
    private const string Expenses = "Expenses";
    private const string AssetRecords = "Assets";
    private const string StockRecords = "Stock";
    private const string Monthly = "Monthly summary";
    private const string Transactions = "Transactions";

    [Parameter] public long AssessmentId { get; set; }

    [Inject] private IGenericDataRepository<Assessment> AssessmentRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<AssessmentSales> SalesRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<AssessmentExpenses> ExpensesRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<AssessmentAsset> AssetsRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<AssessmentStock> StocksRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<AssessmentSalesCategory> SalesCategoryRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<IncomeType> IncomeTypeRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<ExpenseItems> ExpenseItemRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<ExpenseType> ExpenseTypeRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<AssetCategory> AssetCategoryRepository { get; set; } = default!;
    [Inject] private IAssessmentDataValidationService AssessmentDataValidationService { get; set; } = default!;
    [Inject] private ISessionService SessionService { get; set; } = default!;
    [Inject] private IProjectionStateManager ProjectionStateManager { get; set; } = default!;
    [Inject] private ILogger<AssessmentDataImportPage> Logger { get; set; } = default!;
    [Inject] private ToastService ToastService { get; set; } = default!;

    private Assessment? Assessment { get; set; }
    private bool IsLoading { get; set; } = true;
    private bool IsReadingFile { get; set; }
    private bool IsValidating { get; set; }
    private bool IsSaving { get; set; }
    private bool IsRefreshRequired { get; set; }
    private bool SkipInvalidRows { get; set; }
    private bool OverwriteMatchingRecords { get; set; }
    private string? ErrorMessage { get; set; }
    private string? StatusMessage { get; set; }
    private string? FileName { get; set; }
    private string SelectedType { get; set; } = Sales;
    private string SelectedShape { get; set; } = Monthly;
    private AssessmentImportTable? ImportTable { get; set; }
    private Dictionary<string, string> ColumnMappings { get; } =
        new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, Dictionary<string, long>> ReferenceValueMappings { get; } =
        new(StringComparer.OrdinalIgnoreCase);
    private List<ImportIssue> ImportIssues { get; set; } = new();
    private HashSet<int> RowsWithIssues { get; } = new();
    private List<AssessmentSales> PreparedSales { get; set; } = new();
    private List<AssessmentExpenses> PreparedExpenses { get; set; } = new();
    private List<AssessmentAsset> PreparedAssets { get; set; } = new();
    private List<AssessmentStock> PreparedStocks { get; set; } = new();
    private Dictionary<AssessmentSales, List<int>> SalesSourceRows { get; } = new();
    private Dictionary<AssessmentExpenses, List<int>> ExpenseSourceRows { get; } = new();
    private Dictionary<AssessmentAsset, List<int>> AssetSourceRows { get; } = new();
    private Dictionary<AssessmentStock, List<int>> StockSourceRows { get; } = new();

    private List<IncomeType> IncomeTypes { get; set; } = new();
    private List<ExpenseItems> ExpenseItems { get; set; } = new();
    private List<ExpenseType> ExpenseTypes { get; set; } = new();
    private List<AssetCategory> AssetCategories { get; set; } = new();
    private List<AssessmentSalesCategory> AssessmentSalesCategories { get; set; } = new();
    private List<AssessmentSales> ExistingSales { get; set; } = new();
    private List<AssessmentExpenses> ExistingExpenses { get; set; } = new();
    private List<AssessmentAsset> ExistingAssets { get; set; } = new();
    private List<AssessmentStock> ExistingStocks { get; set; } = new();

    private IReadOnlyList<ImportField> Fields => GetFields(SelectedType, SelectedShape);
    private bool IsTransactionImport => SelectedShape == Transactions
        && SelectedType != AssetRecords
        && SelectedType != StockRecords;
    private bool CanImport => Assessment is not null
        && Assessment.StatusId != AssessmentLifecycleStatus.Completed
        && Assessment.StatusId != AssessmentLifecycleStatus.Archived;
    private List<AssessmentSales> SalesRecordsToImport => PreparedSales
        .Where(item => !SkipInvalidRows || HasNoSourceRowIssues(SalesSourceRows, item))
        .ToList();
    private List<AssessmentExpenses> ExpenseRecordsToImport => PreparedExpenses
        .Where(item => !SkipInvalidRows || HasNoSourceRowIssues(ExpenseSourceRows, item))
        .ToList();
    private List<AssessmentAsset> AssetRecordsToImport => PreparedAssets
        .Where(item => !SkipInvalidRows || HasNoSourceRowIssues(AssetSourceRows, item))
        .ToList();
    private List<AssessmentStock> StockRecordsToImport => PreparedStocks
        .Where(item => !SkipInvalidRows || HasNoSourceRowIssues(StockSourceRows, item))
        .ToList();
    private int PreparedCount => SalesRecordsToImport.Count
        + ExpenseRecordsToImport.Count
        + AssetRecordsToImport.Count
        + StockRecordsToImport.Count;
    private bool HasBlockingIssues => ImportIssues.Any(issue => issue.RowNumber == 0)
        || (ImportIssues.Count > 0 && !SkipInvalidRows);
    private bool CanImportPrepared => !HasBlockingIssues && PreparedCount > 0;
    protected override async Task OnParametersSetAsync()
    {
        IsLoading = true;
        IsRefreshRequired = false;
        ErrorMessage = null;
        try
        {
            Assessment = await AssessmentRepository.GetByIdAsync(AssessmentId);
            if (Assessment is null)
            {
                ErrorMessage = "The selected assessment could not be found.";
                return;
            }

            var dataTasks = new Task[]
            {
                LoadSalesAsync(),
                LoadExpensesAsync(),
                LoadAssetsAsync(),
                LoadStocksAsync(),
                LoadReferenceDataAsync()
            };
            await Task.WhenAll(dataTasks);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unable to initialize the import workspace for assessment {AssessmentId}", AssessmentId);
            ErrorMessage = $"Could not load assessment import data: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadSalesAsync() =>
        ExistingSales = (await SalesRepository.GetByFieldAsync("AssessmentId", AssessmentId)).ToList();

    private async Task LoadExpensesAsync() =>
        ExistingExpenses = (await ExpensesRepository.GetByFieldAsync("AssessmentId", AssessmentId)).ToList();

    private async Task LoadAssetsAsync() =>
        ExistingAssets = (await AssetsRepository.GetByFieldAsync("AssessmentId", AssessmentId)).ToList();

    private async Task LoadStocksAsync() =>
        ExistingStocks = (await StocksRepository.GetByFieldAsync("AssessmentId", AssessmentId)).ToList();

    private async Task LoadReferenceDataAsync()
    {
        var incomeTypesTask = IncomeTypeRepository.GetAllAsync();
        var expenseItemsTask = ExpenseItemRepository.GetAllAsync();
        var expenseTypesTask = ExpenseTypeRepository.GetAllAsync();
        var assetCategoriesTask = AssetCategoryRepository.GetAllAsync();
        var assessmentSalesCategoriesTask = SalesCategoryRepository.GetAllAsync(item =>
            item.AssessmentId == AssessmentId && item.Active);

        await Task.WhenAll(
            incomeTypesTask,
            expenseItemsTask,
            expenseTypesTask,
            assetCategoriesTask,
            assessmentSalesCategoriesTask);

        IncomeTypes = (await incomeTypesTask).Where(item => item.Active).ToList();
        ExpenseItems = (await expenseItemsTask).Where(item => item.Active).ToList();
        ExpenseTypes = (await expenseTypesTask).Where(item => item.Active).ToList();
        AssetCategories = (await assetCategoriesTask).Where(item => item.Active).ToList();
        AssessmentSalesCategories = (await assessmentSalesCategoriesTask).ToList();
    }

    private async Task HandleFileSelectedAsync(InputFileChangeEventArgs args)
    {
        ResetPreview();
        ErrorMessage = null;
        StatusMessage = null;
        var file = args.File;
        if (file.Size <= 0 || file.Size > MaximumUploadBytes)
        {
            ErrorMessage = $"Choose a non-empty file no larger than {MaximumUploadBytes / 1024 / 1024} MB.";
            return;
        }

        IsReadingFile = true;
        try
        {
            await using var stream = file.OpenReadStream(MaximumUploadBytes);
            ImportTable = await AssessmentImportFileParser.ParseAsync(stream, file.Name);
            FileName = file.Name;
            ReferenceValueMappings.Clear();
            AutoMapColumns();
            RebuildReferenceMappings();
            StatusMessage = $"Loaded {ImportTable.Rows.Count:N0} data row(s) from {file.Name}.";
        }
        catch (Exception ex)
        {
            Logger.LogWarning(ex, "Could not read uploaded import file {FileName}", file.Name);
            ErrorMessage = $"Could not read the file: {ex.Message}";
            ImportTable = null;
            FileName = null;
        }
        finally
        {
            IsReadingFile = false;
        }
    }

    private void OnTypeChanged(ChangeEventArgs args)
    {
        SelectedType = args.Value?.ToString() ?? Sales;
        if (SelectedType is AssetRecords or StockRecords)
        {
            SelectedShape = Monthly;
        }

        ResetFile();
    }

    private void OnShapeChanged(ChangeEventArgs args)
    {
        SelectedShape = args.Value?.ToString() ?? Monthly;
        ResetFile();
    }

    private void OnSkipInvalidRowsChanged(ChangeEventArgs args)
    {
        SkipInvalidRows = args.Value is bool value && value;
        if (ImportIssues.Count == 0)
        {
            return;
        }

        if (HasBlockingIssues)
        {
            StatusMessage = null;
            ErrorMessage = $"Preview found {ImportIssues.Count:N0} issue(s). Resolve the global issues or choose to skip invalid rows before importing.";
        }
        else
        {
            ErrorMessage = null;
            StatusMessage = $"Preview is ready: {PreparedCount:N0} valid record(s) will be added; {RowsWithIssues.Count:N0} invalid or duplicate row(s) will be skipped.";
        }
    }

    private async Task OnOverwriteMatchingRecordsChanged(ChangeEventArgs args)
    {
        OverwriteMatchingRecords = args.Value is bool value && value;
        if (ImportTable is not null)
        {
            await BuildPreviewAsync();
        }
    }

    private void SetColumnMapping(string targetField, ChangeEventArgs args)
    {
        var sourceHeader = args.Value?.ToString();
        if (ColumnMappings.TryGetValue(targetField, out var previousHeader)
            && !string.Equals(previousHeader, sourceHeader, StringComparison.OrdinalIgnoreCase))
        {
            ReferenceValueMappings.Remove(targetField);
        }

        if (string.IsNullOrWhiteSpace(sourceHeader))
        {
            ColumnMappings.Remove(targetField);
        }
        else
        {
            ColumnMappings[targetField] = sourceHeader;
        }

        RebuildReferenceMappings();
        ResetPreview();
        StatusMessage = null;
        ErrorMessage = null;
    }

    private void SetReferenceMapping(string targetField, string sourceValue, ChangeEventArgs args)
    {
        if (!ReferenceValueMappings.TryGetValue(targetField, out var mappings))
        {
            mappings = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            ReferenceValueMappings[targetField] = mappings;
        }

        if (long.TryParse(args.Value?.ToString(), out var id) && id > 0)
        {
            mappings[sourceValue] = id;
        }
        else
        {
            mappings.Remove(sourceValue);
        }

        ResetPreview();
        StatusMessage = null;
    }

    private async Task BuildPreviewAsync()
    {
        ResetPreview();
        ErrorMessage = null;
        StatusMessage = null;

        if (Assessment is null || ImportTable is null)
        {
            ErrorMessage = "Select a file before validating an import.";
            return;
        }

        if (IsRefreshRequired)
        {
            ErrorMessage = "The assessment data could not be refreshed after a save failure. Reload this page before validating or retrying.";
            return;
        }

        if (!CanImport)
        {
            ErrorMessage = "Completed or archived assessments are read-only and cannot receive imported records.";
            return;
        }

        var missing = Fields
            .Where(field => field.Required && !ColumnMappings.ContainsKey(field.Name))
            .Select(field => field.Label)
            .ToList();
        if (missing.Count > 0)
        {
            ErrorMessage = $"Map the required columns first: {string.Join(", ", missing)}.";
            return;
        }

        IsValidating = true;
        try
        {
            switch (SelectedType)
            {
                case Sales:
                    BuildSalesPreview();
                    break;
                case Expenses:
                    BuildExpensesPreview();
                    break;
                case AssetRecords:
                    BuildAssetsPreview();
                    break;
                case StockRecords:
                    BuildStocksPreview();
                    break;
                default:
                    ErrorMessage = "Select Sales, Expenses, Assets, or Stock.";
                    return;
            }

            if (!ImportIssues.Any(issue => issue.RowNumber == 0) && PreparedCount == 0)
            {
                AddIssue(0, "The file contains no importable data rows.");
            }

            if (!HasBlockingIssues)
            {
                StatusMessage = SkipInvalidRows && ImportIssues.Count > 0
                    ? $"Preview is ready: {PreparedCount:N0} valid record(s) will be added; {RowsWithIssues.Count:N0} invalid or duplicate row(s) will be skipped."
                    : $"Preview is ready: {PreparedCount:N0} record(s) will be added to this assessment.";
            }
            else
            {
                ErrorMessage = $"Preview found {ImportIssues.Count:N0} issue(s). Resolve the global issues or choose to skip invalid rows before importing.";
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unable to validate {ImportType} import for assessment {AssessmentId}", SelectedType, AssessmentId);
            ErrorMessage = $"Could not validate this import: {ex.Message}";
            ResetPreview();
        }
        finally
        {
            IsValidating = false;
        }
    }

    private void BuildSalesPreview()
    {
        var categoryById = AssessmentSalesCategories.ToDictionary(item => item.AssessmentSalesCategoryId);
        if (IsTransactionImport)
        {
            var transactions = new List<SalesTransaction>();
            for (var index = 0; index < ImportTable!.Rows.Count; index++)
            {
                var rowNumber = index + 2;
                var row = ImportTable.Rows[index];
                var categoryId = ReadReferenceId(row, "ProductCategoryId", rowNumber, required: true);
                var incomeTypeId = ReadReferenceId(row, "IncomeTypeId", rowNumber, required: false);
                var amount = ReadDecimal(row, "Amount", rowNumber, required: true);
                var date = ReadDate(row, "Date", rowNumber, required: true);
                ValidateCurrency(row, rowNumber);

                if (categoryId is not long productCategoryId
                    || !categoryById.TryGetValue(productCategoryId, out var category)
                    || amount is null
                    || date is null)
                {
                    continue;
                }

                if (incomeTypeId.HasValue && incomeTypeId.Value != category.IncomeTypeId)
                {
                    AddIssue(rowNumber, "The selected income type does not belong to the mapped product category.");
                    continue;
                }

                var month = GetAssessmentMonth(date.Value, rowNumber);
                if (month is null)
                {
                    continue;
                }

                var description = ReadText(row, "Description");
                if (string.IsNullOrWhiteSpace(description))
                {
                    description = category.AssessmentSalesCategoryName ?? "Imported sales";
                }

                var includeVat = ReadVatFlag(row, "IncludeVAT", rowNumber);
                var vatRate = ReadDecimal(row, "VATRate", rowNumber, required: false) ?? 0m;
                if (RowsWithIssues.Contains(rowNumber))
                {
                    continue;
                }

                transactions.Add(new(
                    productCategoryId,
                    category.IncomeTypeId,
                    description,
                    month.Value,
                    amount.Value,
                    includeVat,
                    vatRate,
                    rowNumber));
            }

            foreach (var group in transactions
                .GroupBy(item => new
                {
                    item.ProductCategoryId,
                    item.IncomeTypeId,
                    Description = item.Description.Trim(),
                    item.IncludeVAT,
                    item.VATRate
                }))
            {
                var salesLine = CreateSalesLine(
                    group.Key.ProductCategoryId,
                    group.Key.IncomeTypeId,
                    group.Key.Description,
                    group.Key.IncludeVAT,
                    group.Key.VATRate,
                    group);
                PreparedSales.Add(salesLine);
                SalesSourceRows[salesLine] = group.Select(item => item.RowNumber).Distinct().ToList();
            }
        }
        else
        {
            for (var index = 0; index < ImportTable!.Rows.Count; index++)
            {
                var rowNumber = index + 2;
                var row = ImportTable.Rows[index];
                var categoryId = ReadReferenceId(row, "ProductCategoryId", rowNumber, required: true);
                var incomeTypeId = ReadReferenceId(row, "IncomeTypeId", rowNumber, required: false);
                ValidateCurrency(row, rowNumber);

                if (categoryId is not long productCategoryId
                    || !categoryById.TryGetValue(productCategoryId, out var category))
                {
                    continue;
                }

                if (incomeTypeId.HasValue && incomeTypeId.Value != category.IncomeTypeId)
                {
                    AddIssue(rowNumber, "The selected income type does not belong to the mapped product category.");
                    continue;
                }

                var description = ReadText(row, "Description");
                if (string.IsNullOrWhiteSpace(description))
                {
                    description = category.AssessmentSalesCategoryName ?? "Imported sales";
                }

                var monthlyValues = ReadMonthlyValues(row, rowNumber);
                var includeVat = ReadVatFlag(row, "IncludeVAT", rowNumber);
                var vatRate = ReadDecimal(row, "VATRate", rowNumber, required: false) ?? 0m;
                if (monthlyValues is null)
                {
                    continue;
                }

                var sameMonthlyAmountUsed = ReadNumberOrBoolean(row, "SameMonthlyAmountUsed", rowNumber);
                var sameMonthlyAmount = ReadDecimal(row, "SameMonthlyAmount", rowNumber, required: false) ?? 0m;
                if (RowsWithIssues.Contains(rowNumber))
                {
                    continue;
                }

                var salesLine = new AssessmentSales
                {
                    AssessmentId = AssessmentId,
                    ProductCategoryId = productCategoryId,
                    IncomeTypeId = category.IncomeTypeId,
                    Description = description,
                    IncludeVAT = includeVat,
                    VATRate = vatRate,
                    SameMonthlyAmountUsed = sameMonthlyAmountUsed,
                    SameMonthlyAmount = sameMonthlyAmount,
                    MonthlyValues = monthlyValues,
                    Active = true
                };
                PreparedSales.Add(salesLine);
                SalesSourceRows[salesLine] = [rowNumber];
            }
        }

        AddSalesDuplicateIssues();
    }

    private void BuildExpensesPreview()
    {
        if (IsTransactionImport)
        {
            var transactions = new List<ExpenseTransaction>();
            for (var index = 0; index < ImportTable!.Rows.Count; index++)
            {
                var rowNumber = index + 2;
                var row = ImportTable.Rows[index];
                var expenseItem = ReadExpenseItem(row, rowNumber);
                var expenseTypeId = ReadReferenceId(row, "ExpenseTypeId", rowNumber, required: true);
                var amount = ReadDecimal(row, "Amount", rowNumber, required: true);
                var date = ReadDate(row, "Date", rowNumber, required: true);
                var isDirectorWages = ReadBoolean(row, "IsDirectorWages", rowNumber) ?? false;
                var isDirectProductionCost = ReadBoolean(row, "IsDirectProductionCost", rowNumber) ?? false;
                var sendToCashBook = ReadBoolean(row, "blSendToCashBook", rowNumber) ?? false;
                ValidateCurrency(row, rowNumber);

                if (expenseItem is null
                    || expenseTypeId is not long typeId
                    || !ExpenseTypes.Any(item => item.ExpenseTypeId == typeId)
                    || amount is null
                    || date is null)
                {
                    continue;
                }

                var month = GetAssessmentMonth(date.Value, rowNumber);
                if (month is null)
                {
                    continue;
                }

                var description = ReadExpenseDescription(row, rowNumber, expenseItem.Name);
                if (description is null)
                {
                    continue;
                }

                if (RowsWithIssues.Contains(rowNumber))
                {
                    continue;
                }

                transactions.Add(new(
                    expenseItem.Id,
                    expenseItem.Name,
                    typeId,
                    description,
                    month.Value,
                    amount.Value,
                    isDirectorWages,
                    isDirectProductionCost,
                    sendToCashBook,
                    rowNumber));
            }

            foreach (var group in transactions
                .GroupBy(item => new
                {
                    ExpenseItemName = NormalizeExpenseItemName(item.ExpenseItemName),
                    item.ExpenseTypeId,
                    Description = NormalizeExpenseItemName(item.Description),
                    item.IsDirectorWages,
                    item.IsDirectProductionCost,
                    item.SendToCashBook
                }))
            {
                var expenseLine = CreateExpenseLine(
                    group.First().ExpenseItemId,
                    group.First().ExpenseItemName,
                    group.Key.ExpenseTypeId,
                    group.First().Description.Trim(),
                    group.Key.IsDirectorWages,
                    group.Key.IsDirectProductionCost,
                    group.Key.SendToCashBook,
                    group);
                PreparedExpenses.Add(expenseLine);
                ExpenseSourceRows[expenseLine] = group.Select(item => item.RowNumber).Distinct().ToList();
            }
        }
        else
        {
            for (var index = 0; index < ImportTable!.Rows.Count; index++)
            {
                var rowNumber = index + 2;
                var row = ImportTable.Rows[index];
                var expenseItem = ReadExpenseItem(row, rowNumber);
                var expenseTypeId = ReadReferenceId(row, "ExpenseTypeId", rowNumber, required: true);
                ValidateCurrency(row, rowNumber);

                if (expenseItem is null
                    || expenseTypeId is not long typeId
                    || !ExpenseTypes.Any(item => item.ExpenseTypeId == typeId))
                {
                    continue;
                }

                var description = ReadExpenseDescription(row, rowNumber, expenseItem.Name);
                if (description is null)
                {
                    continue;
                }

                var monthlyValues = ReadMonthlyValues(row, rowNumber);
                if (monthlyValues is null)
                {
                    continue;
                }

                var isDirectorWages = ReadBoolean(row, "IsDirectorWages", rowNumber) ?? false;
                var isDirectProductionCost = ReadBoolean(row, "IsDirectProductionCost", rowNumber) ?? false;
                var sendToCashBook = ReadBoolean(row, "blSendToCashBook", rowNumber) ?? false;
                var sameMonthlyAmountUsed = ReadBoolean(row, "blSameMonthlyAmountUsed", rowNumber) ?? false;
                var sameMonthlyAmount = ReadDecimal(row, "SameMonthlyAmount", rowNumber, required: false) ?? 0m;
                var percentageOfSalesUsed = ReadBoolean(row, "blPercentageOfSalesUsed", rowNumber) ?? false;
                var percentageOfSalesRate = ReadDecimal(row, "PercentageOfSalesRate", rowNumber, required: false) ?? 0m;
                if (RowsWithIssues.Contains(rowNumber))
                {
                    continue;
                }

                var expenseLine = new AssessmentExpenses
                {
                    AssessmentId = AssessmentId,
                    ExpenseItemId = expenseItem.Id,
                    ExpenseItemName = expenseItem.Name,
                    ExpenseTypeId = typeId,
                    IsDirectorWages = isDirectorWages,
                    IsDirectProductionCost = isDirectProductionCost,
                    Description = description,
                    blSendToCashBook = sendToCashBook,
                    blSameMonthlyAmountUsed = sameMonthlyAmountUsed,
                    SameMonthlyAmount = sameMonthlyAmount,
                    blPercentageOfSalesUsed = percentageOfSalesUsed,
                    PercentageOfSalesRate = percentageOfSalesRate,
                    MonthlyValues = monthlyValues,
                    Active = true
                };
                PreparedExpenses.Add(expenseLine);
                ExpenseSourceRows[expenseLine] = [rowNumber];
            }
        }

        AddExpenseDuplicateIssues();
    }

    private ExpenseItemReference? ReadExpenseItem(
        IReadOnlyDictionary<string, string> row,
        int rowNumber)
    {
        var sourceValue = ReadText(row, "ExpenseItemId");
        if (string.IsNullOrWhiteSpace(sourceValue))
        {
            AddIssue(rowNumber, "Expense item is required.");
            return null;
        }

        if (sourceValue.Length > 255)
        {
            AddIssue(rowNumber, "Expense item names must be 255 characters or fewer.");
            return null;
        }

        var mappedId = GetReferenceMapping("ExpenseItemId", sourceValue);
        if (mappedId > 0)
        {
            var mappedItem = ExpenseItems.FirstOrDefault(item =>
                item.ExpenseItemId == mappedId && item.Active);
            if (mappedItem is null)
            {
                AddIssue(rowNumber, $"The selected preset expense item for '{sourceValue}' is no longer active.");
                return null;
            }

            return new ExpenseItemReference(mappedItem.ExpenseItemId, mappedItem.ExpenseItemName ?? sourceValue);
        }

        return new ExpenseItemReference(null, sourceValue);
    }

    private string? ReadExpenseDescription(
        IReadOnlyDictionary<string, string> row,
        int rowNumber,
        string fallback)
    {
        var description = ReadText(row, "Description");
        if (string.IsNullOrWhiteSpace(description))
        {
            return fallback;
        }

        if (description.Length > MaximumExpenseDescriptionLength)
        {
            AddIssue(rowNumber,
                $"Expense descriptions must be {MaximumExpenseDescriptionLength} characters or fewer.");
            return null;
        }

        return description;
    }

    private void BuildAssetsPreview()
    {
        var assetCategoriesById = AssetCategories.ToDictionary(item => item.AssetCategoryId);
        for (var index = 0; index < ImportTable!.Rows.Count; index++)
        {
            var rowNumber = index + 2;
            var row = ImportTable.Rows[index];
            var assetCategoryId = ReadReferenceId(row, "AssetCategoryId", rowNumber, required: true);
            var openingBalance = ReadDecimal(row, "OpeningBalanceValue", rowNumber, required: true);
            var openingDepreciation = ReadDecimal(row, "OpeningAccumulatedDepreciation", rowNumber, required: false) ?? 0m;
            ValidateCurrency(row, rowNumber);

            if (assetCategoryId is not long categoryId
                || !assetCategoriesById.TryGetValue(categoryId, out var assetCategory)
                || openingBalance is null)
            {
                continue;
            }

            var name = ReadText(row, "AssetName");
            if (string.IsNullOrWhiteSpace(name))
            {
                AddIssue(rowNumber, "Asset name is required.");
                continue;
            }

            var acquisitionDate = ReadDate(row, "AcquisitionDate", rowNumber, required: false);
            var acquisitionMonthValue = ReadInteger(row, "AcquisitionStartMonth", rowNumber);
            var acquisitionMonth = acquisitionMonthValue
                ?? InferAcquisitionMonth(acquisitionDate, rowNumber);
            if (acquisitionMonth is < 0 or > 12)
            {
                AddIssue(rowNumber, "Acquisition start month must be between 0 (pre-existing) and 12.");
                continue;
            }

            var fairValue = ReadDecimal(row, "FairValueAmount", rowNumber, required: false);
            var usefulLife = ReadInteger(row, "UsefulLifeYears", rowNumber, required: false);
            var asset = new AssessmentAsset
            {
                AssessmentId = AssessmentId,
                AssetName = name,
                AssetReference = ReadText(row, "AssetReference") ?? string.Empty,
                AssetCategoryId = categoryId,
                OpeningBalanceValue = openingBalance.Value,
                OpeningAccumulatedDepreciation = openingDepreciation,
                AcquisitionStartMonth = acquisitionMonth,
                AcquisitionDate = acquisitionDate,
                AcquisitionMethod = ReadText(row, "AcquisitionMethod"),
                DepreciationRate = ReadDecimal(row, "DepreciationRate", rowNumber, required: false) ?? assetCategory.DefaultDepreciationRate,
                DepreciationMethod = ReadText(row, "DepreciationMethod"),
                UsefulLifeYears = usefulLife ?? assetCategory.DefaultUsefulLifeYears,
                ValuationBasis = ReadText(row, "ValuationBasis"),
                FairValueAmount = fairValue,
                IsCurrentAsset = ReadBoolean(row, "IsCurrentAsset", rowNumber) ?? assetCategory.IsCurrentAsset,
                IsDepreciable = ReadBoolean(row, "IsDepreciable", rowNumber) ?? assetCategory.IsDepreciable,
                IsTangible = ReadBoolean(row, "IsTangible", rowNumber) ?? true,
                IsImpaired = ReadBoolean(row, "IsImpaired", rowNumber) ?? false,
                ImpairmentReason = ReadText(row, "ImpairmentReason"),
                FinancingStatus = ReadText(row, "FinancingStatus"),
                Remarks = ReadText(row, "Remarks"),
                Active = true
            };
            if (RowsWithIssues.Contains(rowNumber))
            {
                continue;
            }

            PreparedAssets.Add(asset);
            AssetSourceRows[asset] = [rowNumber];
        }

        AddAssetDuplicateIssues();
    }

    private void BuildStocksPreview()
    {
        if (Assessment?.AssessmentModeId == (int)AssessmentMode.Service)
        {
            AddIssue(0, "Service assessments do not use stock records; enter costs through Expenses.");
            return;
        }

        var categoriesById = AssessmentSalesCategories.ToDictionary(
            item => item.AssessmentSalesCategoryId);
        var isManufacturing = Assessment?.AssessmentModeId is
            (int)AssessmentMode.Manufacturing or (int)AssessmentMode.ManufacturingSimplified;

        for (var index = 0; index < ImportTable!.Rows.Count; index++)
        {
            var rowNumber = index + 2;
            var row = ImportTable.Rows[index];
            var categoryId = ReadReferenceId(
                row, "AssessmentSalesCategoryId", rowNumber, required: true);
            var description = ReadText(row, "Description");
            if (string.IsNullOrWhiteSpace(description))
                AddIssue(rowNumber, "Stock item description is required.");

            var openingBalance = ReadDecimal(row, "OpeningBalance", rowNumber, required: true);
            var standardUnitCost = ReadDecimal(row, "StandardUnitCost", rowNumber, required: false) ?? 0m;
            var sameMonthlyAmount = ReadDecimal(row, "SameMonthlyAmount", rowNumber, required: false) ?? 0m;
            if (openingBalance < 0m)
                AddIssue(rowNumber, "OpeningBalance cannot be negative.");
            if (standardUnitCost < 0m)
                AddIssue(rowNumber, "StandardUnitCost cannot be negative.");
            if (sameMonthlyAmount < 0m)
                AddIssue(rowNumber, "SameMonthlyAmount cannot be negative.");
            var monthlyValues = ReadStockMonthlyValues(row, "Month_", rowNumber);
            var productionUnits = ReadStockMonthlyValues(row, "ProductionUnits_Month_", rowNumber);
            var closingStockValues = ReadClosingStockValues(row, rowNumber);
            var includeVat = ReadBoolean(row, "blIncludeVAT", rowNumber) ?? !isManufacturing;
            ValidateCurrency(row, rowNumber);

            if (categoryId is not long assessmentSalesCategoryId
                || !categoriesById.ContainsKey(assessmentSalesCategoryId)
                || openingBalance is null
                || string.IsNullOrWhiteSpace(description)
                || RowsWithIssues.Contains(rowNumber))
            {
                if (categoryId.HasValue && !categoriesById.ContainsKey(categoryId.Value))
                    AddIssue(rowNumber, "The sales category does not exist in this assessment.");
                continue;
            }

            var stock = new AssessmentStock
            {
                AssessmentId = AssessmentId,
                AssessmentSalesCategoryId = assessmentSalesCategoryId,
                Description = description.Trim(),
                OpeningBalance = openingBalance.Value,
                StandardUnitCost = isManufacturing ? standardUnitCost : 0m,
                SameMonthlyAmount = sameMonthlyAmount,
                MonthlyValues = isManufacturing ? new decimal[12] : monthlyValues ?? new decimal[12],
                MonthlyProductionUnits = isManufacturing
                    ? productionUnits ?? new decimal[12]
                    : new decimal[12],
                MonthlyClosingStockValues = isManufacturing
                    ? new decimal?[12]
                    : closingStockValues,
                blIncludeVAT = isManufacturing ? false : includeVat,
                Remarks = ReadText(row, "Remarks"),
                Active = true
            };
            PreparedStocks.Add(stock);
            StockSourceRows[stock] = [rowNumber];
        }

        AddStockDuplicateIssues();
    }

    private decimal[]? ReadStockMonthlyValues(
        IReadOnlyDictionary<string, string> row,
        string prefix,
        int rowNumber)
    {
        var values = new decimal[12];
        for (var month = 1; month <= 12; month++)
        {
            var value = ReadDecimal(row, $"{prefix}{month}", rowNumber, required: false) ?? 0m;
            if (value < 0m)
                AddIssue(rowNumber, $"{prefix}{month} cannot be negative.");
            values[month - 1] = value;
        }

        return RowsWithIssues.Contains(rowNumber) ? null : values;
    }

    private decimal?[] ReadClosingStockValues(
        IReadOnlyDictionary<string, string> row,
        int rowNumber)
    {
        var values = new decimal?[12];
        for (var month = 1; month <= 12; month++)
        {
            var value = ReadDecimal(
                row, $"ClosingStock_Month_{month}", rowNumber, required: false);
            if (value < 0m)
                AddIssue(rowNumber, $"ClosingStock_Month_{month} cannot be negative.");
            values[month - 1] = value;
        }

        return values;
    }

    private AssessmentSales CreateSalesLine(
        long productCategoryId,
        long incomeTypeId,
        string description,
        decimal includeVat,
        decimal vatRate,
        IEnumerable<SalesTransaction> transactions)
    {
        var monthlyValues = new decimal[12];
        foreach (var transaction in transactions)
        {
            monthlyValues[transaction.Month - 1] += transaction.Amount;
        }

        return new AssessmentSales
        {
            AssessmentId = AssessmentId,
            ProductCategoryId = productCategoryId,
            IncomeTypeId = incomeTypeId,
            Description = description,
            IncludeVAT = includeVat,
            VATRate = vatRate,
            MonthlyValues = monthlyValues,
            Active = true
        };
    }

    private AssessmentExpenses CreateExpenseLine(
        long? expenseItemId,
        string expenseItemName,
        long expenseTypeId,
        string description,
        bool isDirectorWages,
        bool isDirectProductionCost,
        bool sendToCashBook,
        IEnumerable<ExpenseTransaction> transactions)
    {
        var monthlyValues = new decimal[12];
        foreach (var transaction in transactions)
        {
            monthlyValues[transaction.Month - 1] += transaction.Amount;
        }

        return new AssessmentExpenses
        {
            AssessmentId = AssessmentId,
            ExpenseItemId = expenseItemId,
            ExpenseItemName = expenseItemName,
            ExpenseTypeId = expenseTypeId,
            IsDirectorWages = isDirectorWages,
            IsDirectProductionCost = isDirectProductionCost,
            Description = description,
            blSendToCashBook = sendToCashBook,
            MonthlyValues = monthlyValues,
            Active = true
        };
    }

    private decimal[]? ReadMonthlyValues(IReadOnlyDictionary<string, string> row, int rowNumber)
    {
        var values = new decimal[12];
        for (var month = 1; month <= 12; month++)
        {
            values[month - 1] = ReadDecimal(row, $"Month_{month}", rowNumber, required: false) ?? 0m;
        }

        return RowsWithIssues.Contains(rowNumber) ? null : values;
    }

    private decimal ReadVatFlag(IReadOnlyDictionary<string, string> row, string target, int rowNumber) =>
        ReadNumberOrBoolean(row, target, rowNumber);

    private decimal ReadNumberOrBoolean(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber)
    {
        var value = ReadText(row, target);
        if (string.IsNullOrWhiteSpace(value))
        {
            return 0m;
        }

        if (TryParseDecimal(value, out var decimalValue))
        {
            return decimalValue;
        }

        if (TryParseBooleanValue(value, out var booleanValue))
        {
            return booleanValue ? 1m : 0m;
        }

        AddIssue(rowNumber, $"{target} must be a number or a yes/no value.");
        return 0m;
    }

    private decimal? ReadDecimal(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber,
        bool required)
    {
        var value = ReadText(row, target);
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                AddIssue(rowNumber, $"{GetLabel(target)} is required.");
            }

            return null;
        }

        if (!TryParseDecimal(value, out var result))
        {
            AddIssue(rowNumber,
                $"'{value}' is not a valid number for {GetLabel(target)} using {Assessment?.CultureName}.");
            return null;
        }

        return result;
    }

    private int? ReadInteger(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber,
        bool required = false)
    {
        var value = ReadText(row, target);
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                AddIssue(rowNumber, $"{GetLabel(target)} is required.");
            }

            return null;
        }

        if (!int.TryParse(value, NumberStyles.Integer, GetCulture(), out var result))
        {
            AddIssue(rowNumber, $"{GetLabel(target)} must be a whole number.");
            return null;
        }

        return result;
    }

    private bool? ReadBoolean(IReadOnlyDictionary<string, string> row, string target, int rowNumber)
    {
        var value = ReadText(row, target);
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (TryParseBooleanValue(value, out var result))
        {
            return result;
        }

        AddIssue(rowNumber, $"{GetLabel(target)} must be true/false, yes/no, or 1/0.");
        return null;
    }

    private DateTime? ReadDate(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber,
        bool required)
    {
        var value = ReadText(row, target);
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                AddIssue(rowNumber, $"{GetLabel(target)} is required.");
            }

            return null;
        }

        if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var serialDate)
            && serialDate >= 1
            && serialDate <= 2_958_465)
        {
            try
            {
                return DateTime.FromOADate(serialDate).Date;
            }
            catch (ArgumentException)
            {
                // Continue with locale-aware text parsing below.
            }
        }

        if (DateTime.TryParse(value, GetCulture(), DateTimeStyles.AllowWhiteSpaces, out var parsed)
            || DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out parsed))
        {
            return parsed.Date;
        }

        AddIssue(rowNumber, $"{GetLabel(target)} is not a valid date.");
        return null;
    }

    private long? ReadReferenceId(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber,
        bool required)
    {
        if (!ColumnMappings.TryGetValue(target, out var sourceHeader))
        {
            if (required)
            {
                AddIssue(rowNumber, $"{GetLabel(target)} must be mapped.");
            }

            return null;
        }

        var value = row.TryGetValue(sourceHeader, out var rawValue) ? rawValue.Trim() : string.Empty;
        if (value.Length == 0)
        {
            if (required)
            {
                AddIssue(rowNumber, $"{GetLabel(target)} is required.");
            }

            return null;
        }

        if (ReferenceValueMappings.TryGetValue(target, out var mappings)
            && mappings.TryGetValue(value, out var id)
            && id > 0)
        {
            return id;
        }

        AddIssue(rowNumber, $"'{value}' does not map to an existing active {GetLabel(target).ToLowerInvariant()}.");
        return null;
    }

    private int? GetAssessmentMonth(DateTime date, int rowNumber)
    {
        if (Assessment?.AssessmentStartDate is not DateTime startDate)
        {
            AddIssue(rowNumber, "The assessment start date is missing; transactions cannot be assigned to projection months.");
            return null;
        }

        var month = ((date.Year - startDate.Year) * 12) + date.Month - startDate.Month + 1;
        if (month is < 1 or > 12)
        {
            AddIssue(rowNumber, $"Transaction date {date:yyyy-MM-dd} is outside the 12-month assessment projection.");
            return null;
        }

        return month;
    }

    private int InferAcquisitionMonth(DateTime? acquisitionDate, int rowNumber)
    {
        if (acquisitionDate is null || Assessment?.AssessmentStartDate is not DateTime startDate)
        {
            return 0;
        }

        if (acquisitionDate.Value < startDate)
        {
            return 0;
        }

        var month = ((acquisitionDate.Value.Year - startDate.Year) * 12)
            + acquisitionDate.Value.Month - startDate.Month + 1;
        if (month is < 1 or > 12)
        {
            AddIssue(rowNumber,
                $"Acquisition date {acquisitionDate.Value:yyyy-MM-dd} is outside the 12-month assessment projection.");
            return 0;
        }

        return month;
    }

    private void ValidateCurrency(IReadOnlyDictionary<string, string> row, int rowNumber)
    {
        var sourceCurrency = ReadText(row, "CurrencyCode");
        if (!string.IsNullOrWhiteSpace(sourceCurrency)
            && !string.Equals(
                sourceCurrency.Trim(),
                Assessment?.CurrencyCode,
                StringComparison.OrdinalIgnoreCase))
        {
            AddIssue(rowNumber,
                $"Currency {sourceCurrency.Trim()} does not match the assessment currency {Assessment?.CurrencyCode}; conversion is not performed.");
        }
    }

    private void AddSalesDuplicateIssues()
    {
        var duplicates = PreparedSales
            .GroupBy(item => new
            {
                item.ProductCategoryId,
                item.IncomeTypeId,
                Description = Normalize(item.Description)
            })
            .Where(group => group.Count() > 1)
            .ToList();

        foreach (var duplicate in duplicates)
        {
            foreach (var item in PreparedSales.Where(item =>
                         item.ProductCategoryId == duplicate.Key.ProductCategoryId
                         && item.IncomeTypeId == duplicate.Key.IncomeTypeId
                         && Normalize(item.Description) == duplicate.Key.Description))
            {
                AddRecordIssue(SalesSourceRows, item,
                    $"The file has more than one monthly summary for '{duplicate.Key.Description}' in the same product category and income type.");
            }
        }

        foreach (var item in PreparedSales)
        {
            var existingMatches = ExistingSales.Where(existing =>
                    existing.ProductCategoryId == item.ProductCategoryId
                    && existing.IncomeTypeId == item.IncomeTypeId
                    && Normalize(existing.Description) == Normalize(item.Description))
                .ToList();
            if (existingMatches.Count == 1 && OverwriteMatchingRecords)
            {
                item.AssessmentSalesId = existingMatches[0].AssessmentSalesId;
            }
            else if (existingMatches.Count > 0)
            {
                AddRecordIssue(SalesSourceRows, item,
                    existingMatches.Count == 1
                        ? $"A sales line for '{item.Description}' already exists in this assessment. Enable overwrite to replace it."
                        : $"More than one existing sales line matches '{item.Description}'; resolve the duplicates before importing.");
            }
        }
    }

    private void AddExpenseDuplicateIssues()
    {
        for (var index = 0; index < PreparedExpenses.Count; index++)
        {
            var item = PreparedExpenses[index];
            var itemName = GetExpenseItemName(item);
            var description = NormalizeExpenseItemName(item.Description);
            var duplicateInFile = PreparedExpenses
                .Where((candidate, candidateIndex) => candidateIndex != index)
                .FirstOrDefault(candidate =>
                    candidate.ExpenseTypeId == item.ExpenseTypeId
                    && AreCloseExpenseNames(itemName, GetExpenseItemName(candidate))
                    && AreCloseExpenseNames(description, NormalizeExpenseItemName(candidate.Description)));
            if (duplicateInFile is not null)
            {
                AddRecordIssue(ExpenseSourceRows, item,
                    $"The file contains duplicate or near-duplicate expense '{itemName}' for the same expense type and description.");
            }

            var duplicateExisting = ExistingExpenses.FirstOrDefault(existing =>
                existing.ExpenseTypeId == item.ExpenseTypeId
                && AreCloseExpenseNames(itemName, GetExpenseItemName(existing))
                && AreCloseExpenseNames(description, NormalizeExpenseItemName(existing.Description)));
            if (duplicateExisting is not null)
            {
                var exactMatches = ExistingExpenses.Where(existing =>
                        existing.ExpenseTypeId == item.ExpenseTypeId
                        && NormalizeExpenseItemName(itemName)
                            == NormalizeExpenseItemName(GetExpenseItemName(existing))
                        && NormalizeExpenseItemName(description)
                            == NormalizeExpenseItemName(existing.Description))
                    .ToList();
                if (exactMatches.Count == 1 && OverwriteMatchingRecords)
                {
                    item.AssessmentExpenseId = exactMatches[0].AssessmentExpenseId;
                }
                else
                {
                    AddRecordIssue(ExpenseSourceRows, item,
                        exactMatches.Count > 1
                            ? $"More than one existing expense line matches '{itemName}'; resolve the duplicates before importing."
                            : exactMatches.Count == 1
                                ? $"An expense line matching '{itemName}' already exists in this assessment. Enable overwrite to replace it."
                                : $"An existing expense line is a near-duplicate of '{itemName}'. It cannot be overwritten automatically.");
                }
            }
        }
    }

    private string GetExpenseItemName(AssessmentExpenses expense) =>
        !string.IsNullOrWhiteSpace(expense.ExpenseItemName)
            ? expense.ExpenseItemName.Trim()
            : expense.ExpenseItemId is long itemId
                ? ExpenseItems.FirstOrDefault(item => item.ExpenseItemId == itemId)?.ExpenseItemName ?? string.Empty
                : string.Empty;

    private static string NormalizeExpenseItemName(string? value) =>
        new((value ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant)
            .ToArray());

    private static bool AreCloseExpenseNames(string? left, string? right)
    {
        var normalizedLeft = NormalizeExpenseItemName(left);
        var normalizedRight = NormalizeExpenseItemName(right);
        if (normalizedLeft.Length == 0 || normalizedRight.Length == 0)
        {
            return false;
        }

        if (normalizedLeft == normalizedRight)
        {
            return true;
        }

        if (Math.Abs(normalizedLeft.Length - normalizedRight.Length) > 1
            || Math.Min(normalizedLeft.Length, normalizedRight.Length) < 6)
        {
            return false;
        }

        var mismatches = 0;
        var leftIndex = 0;
        var rightIndex = 0;
        while (leftIndex < normalizedLeft.Length && rightIndex < normalizedRight.Length)
        {
            if (normalizedLeft[leftIndex] == normalizedRight[rightIndex])
            {
                leftIndex++;
                rightIndex++;
                continue;
            }

            if (++mismatches > 1)
            {
                return false;
            }

            if (normalizedLeft.Length > normalizedRight.Length)
            {
                leftIndex++;
            }
            else if (normalizedRight.Length > normalizedLeft.Length)
            {
                rightIndex++;
            }
            else
            {
                leftIndex++;
                rightIndex++;
            }
        }

        return mismatches <= 1;
    }

    private void AddAssetDuplicateIssues()
    {
        foreach (var group in PreparedAssets.GroupBy(GetAssetDuplicateKey))
        {
            if (group.Count() > 1)
            {
                foreach (var item in group)
                {
                    AddRecordIssue(AssetSourceRows, item,
                        $"The file contains duplicate asset reference/name '{group.Key}'.");
                }
            }
        }

        foreach (var item in PreparedAssets)
        {
            var hasReference = !string.IsNullOrWhiteSpace(item.AssetReference);
            var existingMatches = ExistingAssets.Where(existing =>
                hasReference
                    ? Normalize(existing.AssetReference) == Normalize(item.AssetReference)
                    : Normalize(existing.AssetName) == Normalize(item.AssetName))
                .ToList();
            if (existingMatches.Count == 1 && OverwriteMatchingRecords)
            {
                item.AssessmentAssetId = existingMatches[0].AssessmentAssetId;
            }
            else if (existingMatches.Count > 0)
            {
                AddRecordIssue(AssetSourceRows, item,
                    existingMatches.Count == 1
                        ? $"An asset matching '{(hasReference ? item.AssetReference : item.AssetName)}' already exists in this assessment. Enable overwrite to replace it."
                        : $"More than one existing asset matches '{(hasReference ? item.AssetReference : item.AssetName)}'; resolve the duplicates before importing.");
            }
        }
    }

    private void AddStockDuplicateIssues()
    {
        foreach (var group in PreparedStocks.GroupBy(GetStockDuplicateKey))
        {
            if (group.Count() > 1)
            {
                foreach (var item in group)
                {
                    AddRecordIssue(StockSourceRows, item,
                        $"The file contains duplicate stock item '{item.Description}' in the same sales category.");
                }
            }
        }

        foreach (var item in PreparedStocks)
        {
            var existingMatches = ExistingStocks.Where(existing =>
                    existing.AssessmentSalesCategoryId == item.AssessmentSalesCategoryId
                    && Normalize(existing.Description) == Normalize(item.Description))
                .ToList();
            if (existingMatches.Count == 1 && OverwriteMatchingRecords)
            {
                item.AssessmentStockId = existingMatches[0].AssessmentStockId;
            }
            else if (existingMatches.Count > 0)
            {
                AddRecordIssue(StockSourceRows, item,
                    existingMatches.Count == 1
                        ? $"Stock item '{item.Description}' already exists in this assessment and category. Enable overwrite to replace it."
                        : $"More than one stock item matches '{item.Description}' in this category; resolve the duplicates before importing.");
            }
        }
    }

    private void AddRecordIssue<TEntity>(
        Dictionary<TEntity, List<int>> sourceRows,
        TEntity entity,
        string message)
        where TEntity : class
    {
        if (sourceRows.TryGetValue(entity, out var rows))
        {
            foreach (var rowNumber in rows)
            {
                AddIssue(rowNumber, message);
            }
        }
    }

    private bool HasNoSourceRowIssues<TEntity>(
        Dictionary<TEntity, List<int>> sourceRows,
        TEntity entity)
        where TEntity : class =>
        !sourceRows.TryGetValue(entity, out var rows)
        || rows.All(rowNumber => !RowsWithIssues.Contains(rowNumber));

    private static string GetAssetDuplicateKey(AssessmentAsset asset) =>
        string.IsNullOrWhiteSpace(asset.AssetReference)
            ? Normalize(asset.AssetName)
            : Normalize(asset.AssetReference);

    private static string GetStockDuplicateKey(AssessmentStock stock) =>
        $"{stock.AssessmentSalesCategoryId}|{Normalize(stock.Description)}";

    private void AutoMapColumns()
    {
        ColumnMappings.Clear();
        foreach (var field in Fields)
        {
            var aliases = new[] { field.Name }.Concat(field.Aliases ?? []);
            var matchingHeader = ImportTable!.Headers.FirstOrDefault(header =>
                aliases.Any(alias => string.Equals(
                    NormalizeHeader(alias),
                    NormalizeHeader(header),
                    StringComparison.OrdinalIgnoreCase)));
            if (matchingHeader is not null)
            {
                ColumnMappings[field.Name] = matchingHeader;
            }
        }
    }

    private void RebuildReferenceMappings()
    {
        if (ImportTable is null)
        {
            ReferenceValueMappings.Clear();
            return;
        }

        var referenceFields = Fields
            .Where(field => field.Kind == ImportFieldKind.Reference)
            .ToList();
        var activeTargets = referenceFields
            .Where(field => ColumnMappings.ContainsKey(field.Name))
            .Select(field => field.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var target in ReferenceValueMappings.Keys
                     .Where(target => !activeTargets.Contains(target))
                     .ToList())
        {
            ReferenceValueMappings.Remove(target);
        }

        foreach (var field in referenceFields.Where(field => activeTargets.Contains(field.Name)))
        {
            var sourceHeader = ColumnMappings[field.Name];
            ReferenceValueMappings.TryGetValue(field.Name, out var previousMappings);

            var mappings = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var value in ImportTable.Rows
                         .Select(row => row.TryGetValue(sourceHeader, out var raw) ? raw.Trim() : string.Empty)
                         .Where(value => value.Length > 0)
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var options = GetReferenceOptions(field.Name);
                var previousId = previousMappings is not null
                    && previousMappings.TryGetValue(value, out var mappedId)
                        ? mappedId
                        : 0;
                if (previousId > 0 && options.Any(option => option.Id == previousId))
                {
                    mappings[value] = previousId;
                    continue;
                }

                var option = options.FirstOrDefault(candidate =>
                    (long.TryParse(value, out var sourceId) && candidate.Id == sourceId)
                    || string.Equals(value, candidate.Name, StringComparison.OrdinalIgnoreCase));
                mappings[value] = option?.Id ?? 0;
            }

            ReferenceValueMappings[field.Name] = mappings;
        }
    }

    private IReadOnlyList<ReferenceOption> GetReferenceOptions(string target) =>
        target switch
        {
            "ProductCategoryId" => AssessmentSalesCategories
                .Select(item => new ReferenceOption(
                    item.AssessmentSalesCategoryId,
                    item.AssessmentSalesCategoryName ?? string.Empty))
                .ToList(),
            "IncomeTypeId" => IncomeTypes
                .Select(item => new ReferenceOption(item.IncomeTypeId, item.IncomeTypeName ?? string.Empty))
                .ToList(),
            "ExpenseItemId" => ExpenseItems
                .Select(item => new ReferenceOption(item.ExpenseItemId, item.ExpenseItemName ?? string.Empty))
                .ToList(),
            "ExpenseTypeId" => ExpenseTypes
                .Select(item => new ReferenceOption(item.ExpenseTypeId, item.ExpenseTypeName ?? string.Empty))
                .ToList(),
            "AssetCategoryId" => AssetCategories
                .Select(item => new ReferenceOption(item.AssetCategoryId, item.CategoryName))
                .ToList(),
            "AssessmentSalesCategoryId" => AssessmentSalesCategories
                .Select(item => new ReferenceOption(
                    item.AssessmentSalesCategoryId,
                    item.AssessmentSalesCategoryName ?? string.Empty))
                .ToList(),
            _ => Array.Empty<ReferenceOption>()
        };

    private IReadOnlyList<string> GetReferenceSourceValues(string target) =>
        ReferenceValueMappings.TryGetValue(target, out var map)
            ? map.Keys.OrderBy(value => value, StringComparer.OrdinalIgnoreCase).ToList()
            : Array.Empty<string>();

    private long GetReferenceMapping(string target, string value) =>
        ReferenceValueMappings.TryGetValue(target, out var mappings)
        && mappings.TryGetValue(value, out var id)
            ? id
            : 0;

    private string GetSelectedColumn(string target) =>
        ColumnMappings.TryGetValue(target, out var value) ? value : string.Empty;

    private string ReadText(IReadOnlyDictionary<string, string> row, string target)
    {
        if (!ColumnMappings.TryGetValue(target, out var sourceHeader)
            || !row.TryGetValue(sourceHeader, out var value))
        {
            return string.Empty;
        }

        return value.Trim();
    }

    private bool TryParseDecimal(string value, out decimal result)
    {
        var culture = GetCulture();
        const NumberStyles supportedStyles =
            NumberStyles.Number | NumberStyles.AllowCurrencySymbol | NumberStyles.AllowParentheses;
        return decimal.TryParse(value, supportedStyles, culture, out result)
            || decimal.TryParse(value, supportedStyles, CultureInfo.InvariantCulture, out result);
    }

    private static bool TryParseBooleanValue(string value, out bool result)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "true":
            case "yes":
            case "y":
            case "1":
                result = true;
                return true;
            case "false":
            case "no":
            case "n":
            case "0":
                result = false;
                return true;
            default:
                result = false;
                return false;
        }
    }

    private CultureInfo GetCulture()
    {
        try
        {
            return CultureInfo.GetCultureInfo(Assessment?.CultureName ?? "en-ZA");
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.GetCultureInfo("en-ZA");
        }
    }

    private string FormatAmount(decimal value) => value.ToString("N2", GetCulture());

    private void AddIssue(int rowNumber, string message)
    {
        ImportIssues.Add(new(rowNumber, message));
        if (rowNumber > 0)
        {
            RowsWithIssues.Add(rowNumber);
        }
    }

    private void ResetFile()
    {
        ImportTable = null;
        FileName = null;
        ColumnMappings.Clear();
        ReferenceValueMappings.Clear();
        ResetPreview();
        ErrorMessage = null;
        StatusMessage = null;
    }

    private void ResetPreview()
    {
        ImportIssues.Clear();
        RowsWithIssues.Clear();
        PreparedSales.Clear();
        PreparedExpenses.Clear();
        PreparedAssets.Clear();
        PreparedStocks.Clear();
        SalesSourceRows.Clear();
        ExpenseSourceRows.Clear();
        AssetSourceRows.Clear();
        StockSourceRows.Clear();
    }

    private static IReadOnlyList<ImportField> GetFields(string type, string shape)
    {
        var fields = new List<ImportField>();
        if (type == Sales)
        {
            if (shape == Transactions)
            {
                fields.Add(new("Date", "Transaction date", true, ImportFieldKind.Date, ["TransactionDate"]));
                fields.Add(new("Amount", "Amount", true, ImportFieldKind.Decimal, ["NetAmount", "SalesAmount"]));
            }

            fields.Add(new("ProductCategoryId", "Assessment sales category", true, ImportFieldKind.Reference,
                ["ProductCategory", "ProductCategoryName", "Category", "CategoryName"]));
            fields.Add(new("IncomeTypeId", "Income type", false, ImportFieldKind.Reference,
                ["IncomeType", "IncomeTypeName"]));
            fields.Add(new("Description", "Description", false, ImportFieldKind.Text, ["Name", "Memo"]));
            fields.Add(new("IncludeVAT", "Include VAT", false, ImportFieldKind.Decimal, ["VATIncluded"]));
            fields.Add(new("VATRate", "VAT rate", false, ImportFieldKind.Decimal, ["TaxRate"]));
            if (shape == Monthly)
            {
                fields.Add(new("SameMonthlyAmountUsed", "Same monthly amount used", false, ImportFieldKind.Decimal));
                fields.Add(new("SameMonthlyAmount", "Same monthly amount", false, ImportFieldKind.Decimal));
                AddMonthlyFields(fields);
            }
        }
        else if (type == Expenses)
        {
            if (shape == Transactions)
            {
                fields.Add(new("Date", "Transaction date", true, ImportFieldKind.Date, ["TransactionDate"]));
                fields.Add(new("Amount", "Amount", true, ImportFieldKind.Decimal, ["NetAmount", "ExpenseAmount"]));
            }

            fields.Add(new("ExpenseItemId", "Expense item", true, ImportFieldKind.Reference,
                ["ExpenseItem", "ExpenseItemName", "Category", "CategoryName"]));
            fields.Add(new("ExpenseTypeId", "Expense type", true, ImportFieldKind.Reference,
                ["ExpenseType", "ExpenseTypeName"]));
            fields.Add(new("Description", "Description", false, ImportFieldKind.Text, ["Name", "Memo"]));
            fields.Add(new("IsDirectorWages", "Director wages", false, ImportFieldKind.Boolean));
            fields.Add(new("IsDirectProductionCost", "Direct production cost", false, ImportFieldKind.Boolean));
            fields.Add(new("blSendToCashBook", "Send to cashbook", false, ImportFieldKind.Boolean,
                ["SendToCashBook"]));
            if (shape == Monthly)
            {
                fields.Add(new("blSameMonthlyAmountUsed", "Same monthly amount used", false, ImportFieldKind.Boolean,
                    ["SameMonthlyAmountUsed"]));
                fields.Add(new("SameMonthlyAmount", "Same monthly amount", false, ImportFieldKind.Decimal));
                fields.Add(new("blPercentageOfSalesUsed", "Percentage of sales used", false, ImportFieldKind.Boolean,
                    ["PercentageOfSalesUsed"]));
                fields.Add(new("PercentageOfSalesRate", "Percentage of sales rate", false, ImportFieldKind.Decimal));
                AddMonthlyFields(fields);
            }
        }
        else if (type == StockRecords)
        {
            fields.Add(new("Description", "Stock item description", true, ImportFieldKind.Text));
            fields.Add(new("AssessmentSalesCategoryId", "Sales category", true, ImportFieldKind.Reference,
                ["AssessmentSalesCategory", "AssessmentSalesCategoryName", "SalesCategory", "Category"]));
            fields.Add(new("OpeningBalance", "Opening stock balance", true, ImportFieldKind.Decimal));
            fields.Add(new("StandardUnitCost", "Standard unit cost", false, ImportFieldKind.Decimal));
            fields.Add(new("blIncludeVAT", "Include VAT", false, ImportFieldKind.Boolean,
                ["IncludeVAT", "VATIncluded"]));
            fields.Add(new("SameMonthlyAmount", "Same monthly amount", false, ImportFieldKind.Decimal));
            for (var month = 1; month <= 12; month++)
            {
                fields.Add(new($"Month_{month}", $"Month {month} purchases/additions", false,
                    ImportFieldKind.Decimal, [$"M{month}", $"Month{month}"]));
                fields.Add(new($"ProductionUnits_Month_{month}", $"Month {month} production units",
                    false, ImportFieldKind.Decimal));
                fields.Add(new($"ClosingStock_Month_{month}", $"Month {month} closing stock",
                    false, ImportFieldKind.Decimal));
            }

            fields.Add(new("Remarks", "Remarks", false, ImportFieldKind.Text));
        }
        else
        {
            fields.Add(new("AssetName", "Asset name", true, ImportFieldKind.Text));
            fields.Add(new("AssetCategoryId", "Asset category", true, ImportFieldKind.Reference,
                ["AssetCategory", "CategoryName"]));
            fields.Add(new("AssetReference", "Asset reference", false, ImportFieldKind.Text, ["Reference", "SerialNumber"]));
            fields.Add(new("OpeningBalanceValue", "Opening balance value", true, ImportFieldKind.Decimal,
                ["OpeningValue", "Cost"]));
            fields.Add(new("OpeningAccumulatedDepreciation", "Opening accumulated depreciation", false,
                ImportFieldKind.Decimal, ["AccumulatedDepreciation"]));
            fields.Add(new("AcquisitionStartMonth", "Acquisition start month", false, ImportFieldKind.Integer));
            fields.Add(new("AcquisitionDate", "Acquisition date", false, ImportFieldKind.Date));
            fields.Add(new("AcquisitionMethod", "Acquisition method", false, ImportFieldKind.Text));
            fields.Add(new("DepreciationRate", "Depreciation rate", false, ImportFieldKind.Decimal));
            fields.Add(new("DepreciationMethod", "Depreciation method", false, ImportFieldKind.Text));
            fields.Add(new("UsefulLifeYears", "Useful life (years)", false, ImportFieldKind.Integer));
            fields.Add(new("ValuationBasis", "Valuation basis", false, ImportFieldKind.Text));
            fields.Add(new("FairValueAmount", "Fair value amount", false, ImportFieldKind.Decimal));
            fields.Add(new("IsCurrentAsset", "Current asset", false, ImportFieldKind.Boolean));
            fields.Add(new("IsDepreciable", "Depreciable", false, ImportFieldKind.Boolean));
            fields.Add(new("IsTangible", "Tangible", false, ImportFieldKind.Boolean));
            fields.Add(new("IsImpaired", "Impaired", false, ImportFieldKind.Boolean));
            fields.Add(new("ImpairmentReason", "Impairment reason", false, ImportFieldKind.Text));
            fields.Add(new("FinancingStatus", "Financing status", false, ImportFieldKind.Text));
            fields.Add(new("Remarks", "Remarks", false, ImportFieldKind.Text));
        }

        fields.Add(new("CurrencyCode", "Currency code", false, ImportFieldKind.Text));
        return fields;
    }

    private static void AddMonthlyFields(List<ImportField> fields)
    {
        for (var month = 1; month <= 12; month++)
        {
            fields.Add(new($"Month_{month}", $"Month {month}", false, ImportFieldKind.Decimal,
                [$"M{month}", $"Month{month}"]));
        }
    }

    private static string GetLabel(string target) =>
        target switch
        {
            "Date" => "Transaction date",
            "Amount" => "Amount",
            "ProductCategoryId" => "Assessment sales category",
            "IncomeTypeId" => "Income type",
            "ExpenseItemId" => "Expense item",
            "ExpenseTypeId" => "Expense type",
            "AssetCategoryId" => "Asset category",
            "AssessmentSalesCategoryId" => "Sales category",
            "OpeningBalance" => "Opening stock balance",
            "OpeningBalanceValue" => "Opening balance value",
            "AcquisitionStartMonth" => "Acquisition start month",
            "AcquisitionDate" => "Acquisition date",
            _ => target
        };

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToUpperInvariant();

    private static string NormalizeHeader(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private async Task ImportAsync()
    {
        if (!CanImport)
        {
            ErrorMessage = "Completed or archived assessments are read-only and cannot receive imported records.";
            return;
        }

        if (HasBlockingIssues || PreparedCount == 0)
        {
            ErrorMessage = "Resolve global issues, or enable skipping invalid rows, before importing.";
            return;
        }

        IsSaving = true;
        ErrorMessage = null;
        StatusMessage = null;
        var imported = 0;
        var updated = 0;
        var totalToImport = PreparedCount;
        var skippedRows = RowsWithIssues.Count;
        var hasSkippedRows = SkipInvalidRows && skippedRows > 0;
        try
        {
            if (SelectedType == Sales)
            {
                foreach (var item in SalesRecordsToImport)
                {
                    if (item.AssessmentSalesId > 0) updated++;
                    if (!await SalesRepository.SaveAsync(item))
                    {
                        throw new InvalidOperationException("The repository declined to save a sales line.");
                    }

                    imported++;
                }
            }
            else if (SelectedType == Expenses)
            {
                foreach (var item in ExpenseRecordsToImport)
                {
                    if (item.AssessmentExpenseId > 0) updated++;
                    if (!await ExpensesRepository.SaveAsync(item))
                    {
                        throw new InvalidOperationException("The repository declined to save an expense line.");
                    }

                    imported++;
                }
            }
            else if (SelectedType == AssetRecords)
            {
                foreach (var item in AssetRecordsToImport)
                {
                    if (item.AssessmentAssetId > 0) updated++;
                    if (!await AssetsRepository.SaveAsync(item))
                    {
                        throw new InvalidOperationException("The repository declined to save an asset.");
                    }

                    imported++;
                }
            }
            else if (SelectedType == StockRecords)
            {
                foreach (var item in StockRecordsToImport)
                {
                    if (item.AssessmentStockId > 0) updated++;
                    if (!await StocksRepository.SaveAsync(item))
                    {
                        throw new InvalidOperationException("The repository declined to save a stock item.");
                    }

                    imported++;
                }

                await ProjectionStateManager.InvalidateDataAsync(
                    "stock",
                    AssessmentId,
                    AssessmentId);
            }
            else
            {
                throw new InvalidOperationException($"Import type '{SelectedType}' is not supported.");
            }

            ResetPreview();
            await RefreshExistingDataAsync();
            await RefreshAssessmentIndicatorsAsync();
            var assessmentLabel = Assessment?.CaseNumber
                ?? AssessmentId.ToString(CultureInfo.InvariantCulture);
            StatusMessage = updated > 0
                ? $"Imported {imported - updated:N0} new and updated {updated:N0} existing record(s) in assessment {assessmentLabel}."
                : $"Imported {imported:N0} record(s) into assessment {assessmentLabel}.";
            if (hasSkippedRows)
            {
                ToastService.ShowWarning(
                    $"Imported {imported - updated:N0} new and updated {updated:N0} existing record(s); skipped {skippedRows:N0} invalid or duplicate row(s).");
            }
            else
            {
                ToastService.ShowSuccess(StatusMessage);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex,
                "Import failed for assessment {AssessmentId} after {ImportedCount} records",
                AssessmentId,
                imported);
            ErrorMessage = imported == totalToImport
                ? $"All {imported:N0} records were saved, but the import could not be fully refreshed: {ex.Message}"
                : imported == 0
                ? $"Import failed before any records were saved: {ex.Message}"
                : $"Import stopped after saving {imported:N0} of {totalToImport:N0} records. Check the assessment before retrying. Error: {ex.Message}";
            ToastService.ShowError(ErrorMessage);

            if (imported > 0 && imported < totalToImport)
            {
                ResetPreview();
                await TryRefreshExistingDataAsync();
                await RefreshAssessmentIndicatorsAsync();
            }
            else if (imported == totalToImport && totalToImport > 0)
            {
                IsRefreshRequired = true;
                await RefreshAssessmentIndicatorsAsync();
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    private async Task RefreshAssessmentIndicatorsAsync()
    {
        if (SessionService.AssessmentId != AssessmentId || Assessment is null)
        {
            return;
        }

        try
        {
            var dataStatus = await AssessmentDataValidationService.ValidateAssessmentDataAsync(
                AssessmentId);
            SessionService.SetActiveAssessment(
                SessionService.CaseNumber,
                AssessmentId,
                SessionService.BusinessId ?? Assessment.BusinessId,
                SessionService.BusinessName,
                SessionService.ClientId ?? 0,
                SessionService.ClientName,
                SessionService.AssessmentType,
                dataStatus.HasAssets,
                dataStatus.HasExpenses,
                dataStatus.HasSales,
                dataStatus.HasStock,
                dataStatus.HasReports,
                dataStatus.HasReviews,
                dataStatus.HasReviews,
                dataStatus.HasDebtorsCreditors,
                dataStatus.HasLoans);
            SessionService.SetAssessmentModeAndLocale(
                Assessment.AssessmentModeId,
                Assessment.CurrencyCode,
                Assessment.CultureName);
        }
        catch (Exception exception)
        {
            Logger.LogError(exception,
                "Unable to refresh assessment indicators after importing into assessment {AssessmentId}",
                AssessmentId);
            ToastService.ShowWarning(
                "The records were saved, but the assessment navigation indicators could not be refreshed. Reload the assessment to update them.");
        }
    }

    private async Task RefreshExistingDataAsync()
    {
        await Task.WhenAll(
            LoadSalesAsync(),
            LoadExpensesAsync(),
            LoadAssetsAsync(),
            LoadStocksAsync());
    }

    private async Task TryRefreshExistingDataAsync()
    {
        try
        {
            await RefreshExistingDataAsync();
        }
        catch (Exception ex)
        {
            IsRefreshRequired = true;
            Logger.LogError(ex,
                "Could not refresh existing import records after a partial save for assessment {AssessmentId}",
                AssessmentId);
            ErrorMessage += " Reload this page before validating or retrying.";
        }
    }

    private sealed record ImportField(
        string Name,
        string Label,
        bool Required,
        ImportFieldKind Kind,
        string[]? Aliases = null);

    private enum ImportFieldKind
    {
        Text,
        Decimal,
        Integer,
        Boolean,
        Date,
        Reference
    }

    private sealed record ReferenceOption(long Id, string Name);
    private sealed record ImportIssue(int RowNumber, string Message);
    private sealed record SalesTransaction(
        long ProductCategoryId,
        long IncomeTypeId,
        string Description,
        int Month,
        decimal Amount,
        decimal IncludeVAT,
        decimal VATRate,
        int RowNumber);
    private sealed record ExpenseTransaction(
        long? ExpenseItemId,
        string ExpenseItemName,
        long ExpenseTypeId,
        string Description,
        int Month,
        decimal Amount,
        bool IsDirectorWages,
        bool IsDirectProductionCost,
        bool SendToCashBook,
        int RowNumber);
    private sealed record ExpenseItemReference(long? Id, string Name);
}
