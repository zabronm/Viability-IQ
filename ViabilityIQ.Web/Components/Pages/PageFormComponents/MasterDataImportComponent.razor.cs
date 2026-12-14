using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages.PageFormComponents;

public partial class MasterDataImportComponent
{
    private const long MaximumUploadBytes = 10 * 1024 * 1024;
    private const int MaximumPreviewRows = 10;

    [Inject] private IGenericDataRepository<BusinessSector> BusinessSectorRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<Client> ClientRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<Business> BusinessRepository { get; set; } = default!;
    [Inject] private IDDLookupService LookupService { get; set; } = default!;
    [Inject] private IGenericDataRepository<Bank> BankRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<ProductCategory> ProductCategoryRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<IncomeType> IncomeTypeRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<AssetCategory> AssetCategoryRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<ExpenseType> ExpenseTypeRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<ExpenseItems> ExpenseItemRepository { get; set; } = default!;
    [Inject] private IGenericDataRepository<LoanType> LoanTypeRepository { get; set; } = default!;
    [Inject] private ILogger<MasterDataImportComponent> Logger { get; set; } = default!;
    [Inject] private ToastService ToastService { get; set; } = default!;

    private readonly List<PreparedMasterRecord> PreparedRecords = [];
    private readonly List<ImportIssue> ImportIssues = [];
    private readonly List<SkippedDuplicate> SkippedDuplicates = [];
    private List<BusinessSector> ExistingBusinessSectors = [];
    private List<Client> ExistingClients = [];
    private List<Business> ExistingBusinesses = [];
    private List<BusinessSector> BusinessSectors = [];
    private List<LookupItem> ClientTypes = [];
    private List<LookupItem> Genders = [];
    private List<LookupItem> Races = [];
    private List<LookupItem> Provinces = [];
    private List<Bank> ExistingBanks = [];
    private List<ProductCategory> ExistingProductCategories = [];
    private List<IncomeType> IncomeTypes = [];
    private List<AssetCategory> ExistingAssetCategories = [];
    private List<ExpenseType> ExistingExpenseTypes = [];
    private List<ExpenseItems> ExistingExpenseItems = [];
    private List<LoanType> ExistingLoanTypes = [];

    private string SelectedType { get; set; } = MasterDataType.BusinessSectors;
    private AssessmentImportTable? ImportTable { get; set; }
    private string? FileName { get; set; }
    private string? ErrorMessage { get; set; }
    private string? StatusMessage { get; set; }
    private bool IsLoadingLookups { get; set; } = true;
    private bool IsReadingFile { get; set; }
    private bool IsValidating { get; set; }
    private bool IsSaving { get; set; }
    private bool IsPreviewReady { get; set; }
    private bool IsRefreshRequired { get; set; }
    private bool SkipInvalidRows { get; set; }
    private Dictionary<string, string> ColumnMappings { get; } =
        new(StringComparer.OrdinalIgnoreCase);

    private bool CanImport => IsPreviewReady
        && !ImportIssues.Any(issue => issue.RowNumber == 0)
        && (ImportIssues.Count == 0 || SkipInvalidRows)
        && PreparedRecords.Count > 0
        && !IsSaving
        && !IsLoadingLookups
        && !IsRefreshRequired;

    private IReadOnlyList<MasterDataTemplate> Templates { get; } =
    [
        new(MasterDataType.BusinessSectors, "Business Sectors", "/templates/master-business-sectors-template.csv"),
        new(MasterDataType.Clients, "Clients", "/templates/master-clients-template.csv"),
        new(MasterDataType.Businesses, "Businesses", "/templates/master-businesses-template.csv"),
        new(MasterDataType.Banks, "Banks/Funders", "/templates/master-banks-funders-template.csv"),
        new(MasterDataType.ProductCategories, "Product/Service Categories", "/templates/master-product-service-categories-template.csv"),
        new(MasterDataType.AssetCategories, "Asset Categories", "/templates/master-asset-categories-template.csv"),
        new(MasterDataType.ExpenseTypes, "Expense Types/Categories", "/templates/master-expense-types-template.csv"),
        new(MasterDataType.ExpenseItems, "Expense Items", "/templates/master-expense-items-template.csv"),
        new(MasterDataType.LoanTypes, "Loan Types/Categories", "/templates/master-loan-types-template.csv")
    ];

    private MasterDataTemplate SelectedTemplate =>
        Templates.First(template => template.Type == SelectedType);
    private IReadOnlyList<MasterImportField> Fields => GetFields(SelectedType);

    protected override Task OnInitializedAsync() => LoadSelectedCatalogAsync();

    private async Task OnTypeChanged(ChangeEventArgs args)
    {
        var selected = args.Value?.ToString();
        if (selected is null || !Templates.Any(template => template.Type == selected))
            return;

        SelectedType = selected;
        ResetFile();
        await LoadSelectedCatalogAsync();
    }

    private async Task<bool> LoadSelectedCatalogAsync()
    {
        IsLoadingLookups = true;
        ErrorMessage = null;
        try
        {
            switch (SelectedType)
            {
                case MasterDataType.BusinessSectors:
                    ExistingBusinessSectors = (await BusinessSectorRepository.GetAllAsync()).ToList();
                    break;
                case MasterDataType.Clients:
                    var clientsTask = ClientRepository.GetAllAsync();
                    var clientTypesTask = LookupService.GetLookupOptionsAsync(DDLookupEnums.ClientTypes);
                    var gendersTask = LookupService.GetLookupOptionsAsync(DDLookupEnums.Genders);
                    var racesTask = LookupService.GetLookupOptionsAsync(DDLookupEnums.Races);
                    var provincesTask = LookupService.GetLookupOptionsAsync(DDLookupEnums.Provinces);
                    await Task.WhenAll(clientsTask, clientTypesTask, gendersTask, racesTask, provincesTask);
                    ExistingClients = (await clientsTask).ToList();
                    ClientTypes = (await clientTypesTask).ToList();
                    Genders = (await gendersTask).ToList();
                    Races = (await racesTask).ToList();
                    Provinces = (await provincesTask).ToList();
                    break;
                case MasterDataType.Businesses:
                    var businessesTask = BusinessRepository.GetAllAsync();
                    var sectorsTask = BusinessSectorRepository.GetAllAsync();
                    var ownersTask = ClientRepository.GetAllAsync();
                    var businessProvincesTask =
                        LookupService.GetLookupOptionsAsync(DDLookupEnums.Provinces);
                    await Task.WhenAll(businessesTask, sectorsTask, ownersTask, businessProvincesTask);
                    ExistingBusinesses = (await businessesTask).ToList();
                    BusinessSectors = (await sectorsTask).Where(item => item.Active).ToList();
                    ExistingClients = (await ownersTask).ToList();
                    Provinces = (await businessProvincesTask).ToList();
                    break;
                case MasterDataType.Banks:
                    ExistingBanks = (await BankRepository.GetAllAsync()).ToList();
                    break;
                case MasterDataType.ProductCategories:
                    var productCategoriesTask = ProductCategoryRepository.GetAllAsync();
                    var incomeTypesTask = IncomeTypeRepository.GetAllAsync();
                    await Task.WhenAll(productCategoriesTask, incomeTypesTask);
                    ExistingProductCategories = (await productCategoriesTask).ToList();
                    IncomeTypes = (await incomeTypesTask).Where(item => item.Active).ToList();
                    break;
                case MasterDataType.AssetCategories:
                    ExistingAssetCategories = (await AssetCategoryRepository.GetAllAsync()).ToList();
                    break;
                case MasterDataType.ExpenseTypes:
                    ExistingExpenseTypes = (await ExpenseTypeRepository.GetAllAsync()).ToList();
                    break;
                case MasterDataType.ExpenseItems:
                    ExistingExpenseItems = (await ExpenseItemRepository.GetAllAsync()).ToList();
                    break;
                case MasterDataType.LoanTypes:
                    ExistingLoanTypes = (await LoanTypeRepository.GetAllAsync()).ToList();
                    break;
                default:
                    throw new InvalidOperationException("The selected master-data import type is not supported.");
            }

            IsRefreshRequired = false;
            return true;
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not load lookup data for master-data import type {ImportType}", SelectedType);
            ErrorMessage =
                $"Could not load {SelectedTemplate.Label.ToLowerInvariant()} data and required lookups: {exception.GetBaseException().Message}";
            IsRefreshRequired = true;
            return false;
        }
        finally
        {
            IsLoadingLookups = false;
        }
    }

    private async Task HandleFileSelectedAsync(InputFileChangeEventArgs args)
    {
        ResetFile();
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
            AutoMapColumns();
            StatusMessage = $"Loaded {ImportTable.Rows.Count:N0} data row(s). Validate the file to review new and duplicate records.";
        }
        catch (Exception exception)
        {
            Logger.LogWarning(exception, "Could not read uploaded master-data file {FileName}", file.Name);
            ErrorMessage = $"Could not read the file: {exception.Message}";
            ImportTable = null;
            FileName = null;
        }
        finally
        {
            IsReadingFile = false;
        }
    }

    private void BuildPreview()
    {
        ResetPreview();
        ErrorMessage = null;
        StatusMessage = null;

        if (IsRefreshRequired)
        {
            ErrorMessage = "Reload the current master data before validating or retrying this import.";
            return;
        }

        if (ImportTable is null)
        {
            ErrorMessage = "Choose a CSV or .xlsx file before validating an import.";
            return;
        }

        IsValidating = true;
        try
        {
            var unmappedRequiredFields = Fields
                .Where(field => field.Required && !ColumnMappings.ContainsKey(field.Name))
                .Select(field => field.Label)
                .ToList();
            if (unmappedRequiredFields.Count > 0)
            {
                ImportIssues.Add(new(0,
                    $"Map required fields before validating: {string.Join(", ", unmappedRequiredFields)}."));
                IsPreviewReady = true;
                ErrorMessage = "Map the required fields to columns in the uploaded file.";
                return;
            }

            var seenKeys = GetExistingKeys();
            for (var index = 0; index < ImportTable.Rows.Count; index++)
            {
                var rowNumber = index + 2;
                var row = ImportTable.Rows[index];
                var issueCount = ImportIssues.Count;
                var entity = BuildEntity(row, rowNumber);
                if (entity is null || ImportIssues.Count != issueCount)
                    continue;

                var validationResults = new List<ValidationResult>();
                if (!Validator.TryValidateObject(
                        entity,
                        new ValidationContext(entity),
                        validationResults,
                        validateAllProperties: true))
                {
                    foreach (var validationResult in validationResults)
                        ImportIssues.Add(new(rowNumber, validationResult.ErrorMessage ?? "The row is invalid."));
                    continue;
                }

                var key = GetDuplicateKey(entity);
                if (!seenKeys.Add(key))
                {
                    SkippedDuplicates.Add(new(rowNumber, GetDuplicateMessage(entity)));
                    continue;
                }

                PreparedRecords.Add(new(rowNumber, GetRecordName(entity), entity));
            }

            IsPreviewReady = true;
            if (ImportIssues.Count > 0 && !SkipInvalidRows)
            {
                ErrorMessage = $"Found {ImportIssues.Count:N0} invalid row(s). Correct the rows or choose to skip invalid rows and import the valid records.";
            }
            else if (PreparedRecords.Count == 0 && SkippedDuplicates.Count > 0)
            {
                StatusMessage = $"No new records to import. Skipped {SkippedDuplicates.Count:N0} duplicate row(s).";
            }
            else if (PreparedRecords.Count == 0)
            {
                ErrorMessage = "The file contains no importable data rows.";
            }
            else
            {
                StatusMessage = SkipInvalidRows
                    ? $"{PreparedRecords.Count:N0} valid record(s) ready; {ImportIssues.Count:N0} invalid and {SkippedDuplicates.Count:N0} duplicate row(s) will be skipped."
                    : $"{PreparedRecords.Count:N0} new record(s) ready to import; {SkippedDuplicates.Count:N0} duplicate row(s) will be skipped.";
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Could not validate master-data import type {ImportType}", SelectedType);
            ErrorMessage = $"Could not validate the file: {exception.Message}";
            ResetPreview();
        }
        finally
        {
            IsValidating = false;
        }
    }

    private object? BuildEntity(IReadOnlyDictionary<string, string> row, int rowNumber)
    {
        switch (SelectedType)
        {
            case MasterDataType.BusinessSectors:
                return new BusinessSector
                {
                    BusinessSectorName = ReadRequiredText(row, "BusinessSectorName", rowNumber),
                    Remarks = ReadText(row, "Remarks"),
                    Active = true
                };
            case MasterDataType.Clients:
                return BuildClient(row, rowNumber);
            case MasterDataType.Businesses:
                return BuildBusiness(row, rowNumber);
            case MasterDataType.Banks:
                return new Bank
                {
                    BankName = ReadRequiredText(row, "BankName", rowNumber) ?? string.Empty,
                    ShortName = ReadText(row, "ShortName"),
                    Remarks = ReadText(row, "Remarks"),
                    Active = true
                };
            case MasterDataType.ProductCategories:
                return BuildProductCategory(row, rowNumber);
            case MasterDataType.AssetCategories:
                return BuildAssetCategory(row, rowNumber);
            case MasterDataType.ExpenseTypes:
                return new ExpenseType
                {
                    ExpenseTypeName = ReadRequiredText(row, "ExpenseTypeName", rowNumber),
                    Remarks = ReadText(row, "Remarks"),
                    Active = true
                };
            case MasterDataType.ExpenseItems:
                return new ExpenseItems
                {
                    ExpenseItemName = ReadRequiredText(row, "ExpenseItemName", rowNumber),
                    Remarks = ReadText(row, "Remarks"),
                    Active = true
                };
            case MasterDataType.LoanTypes:
                return new LoanType
                {
                    LoanTypeName = ReadRequiredText(row, "LoanTypeName", rowNumber),
                    ShortName = ReadText(row, "ShortName"),
                    Remarks = ReadText(row, "Remarks"),
                    Active = true
                };
            default:
                AddIssue(rowNumber, "Select a supported master-data type.");
                return null;
        }
    }

    private Client BuildClient(IReadOnlyDictionary<string, string> row, int rowNumber)
    {
        var client = new Client
        {
            FullName = ReadRequiredText(row, "FullName", rowNumber),
            IDNumber = ReadRequiredText(row, "IDNumber", rowNumber),
            ClientTypeId = ResolveLookup(
                row, "ClientTypeName", rowNumber, ClientTypes,
                item => item.Description, item => item.Id, required: true),
            GenderId = ResolveLookup(
                row, "GenderName", rowNumber, Genders,
                item => item.Description, item => item.Id, required: false),
            RaceId = ResolveLookup(
                row, "RaceName", rowNumber, Races,
                item => item.Description, item => item.Id, required: false),
            ProvinceId = ResolveLookup(
                row, "ProvinceName", rowNumber, Provinces,
                item => item.Description, item => item.Id, required: false),
            SA_ID = ReadBoolean(row, "SA_ID", rowNumber) ?? false,
            Telephone = ReadText(row, "Telephone"),
            Mobile = ReadText(row, "Mobile"),
            Email = ReadText(row, "Email"),
            FaxNumber = ReadText(row, "FaxNumber"),
            Address_Street = ReadText(row, "Address_Street"),
            Address_Surburb = ReadText(row, "Address_Surburb"),
            Address_CityTown = ReadText(row, "Address_CityTown"),
            Address_Postal = ReadText(row, "Address_Postal"),
            Address_PostalLocation = ReadText(row, "Address_PostalLocation"),
            Address_PostalCity = ReadText(row, "Address_PostalCity"),
            Address_PostalCode = ReadText(row, "Address_PostalCode"),
            Country = ReadText(row, "Country"),
            Remarks = ReadText(row, "Remarks"),
            Active = true
        };
        return client;
    }

    private Business BuildBusiness(IReadOnlyDictionary<string, string> row, int rowNumber)
    {
        var businessName = ReadRequiredText(row, "BusinessName", rowNumber);
        var sectorId = ResolveLookup(
            row, "BusinessSectorName", rowNumber, BusinessSectors,
            item => item.BusinessSectorName, item => item.BusinessSectorId, required: true);
        var clientIdNumber = ReadText(row, "ClientIDNumber");
        var clientName = ReadText(row, "ClientName");
        var matchingClients = ExistingClients.Where(client =>
                (!string.IsNullOrWhiteSpace(clientIdNumber)
                    && string.Equals(client.IDNumber?.Trim(), clientIdNumber, StringComparison.OrdinalIgnoreCase))
                || (string.IsNullOrWhiteSpace(clientIdNumber)
                    && !string.IsNullOrWhiteSpace(clientName)
                    && string.Equals(client.FullName?.Trim(), clientName, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (matchingClients.Count != 1)
        {
            AddIssue(rowNumber, matchingClients.Count == 0
                ? "Client owner must match an existing client by name or ID/passport number."
                : "Client owner name is not unique; map the Client ID/passport column instead.");
        }

        var registeredDate = ReadDate(row, "RegisteredDate", rowNumber);
        var provinceId = ResolveLookup(
            row, "ProvinceName", rowNumber, Provinces,
            item => item.Description, item => item.Id, required: false);
        return new Business
        {
            BusinessName = businessName,
            BusinessSectorId = sectorId,
            ClientId = matchingClients.Count == 1 ? matchingClients[0].ClientId : 0,
            BusinessCode = ReadText(row, "BusinessCode"),
            IsRegistered = ReadBoolean(row, "IsRegistered", rowNumber) ?? false,
            IsVATRegistered = ReadBoolean(row, "IsVATRegistered", rowNumber) ?? false,
            IsBEE_Exempt = ReadBoolean(row, "IsBEE_Exempt", rowNumber) ?? false,
            RegisteredDate = registeredDate,
            CKNumber = ReadText(row, "CKNumber"),
            ContactPerson = ReadText(row, "ContactPerson"),
            Street_Address = ReadText(row, "Street_Address"),
            Surburb = ReadText(row, "Surburb"),
            CityTown = ReadText(row, "CityTown"),
            ProvinceId = provinceId,
            Country = ReadText(row, "Country"),
            Postal_Address = ReadText(row, "Postal_Address"),
            Postal_CityTown = ReadText(row, "Postal_CityTown"),
            PostalCode = ReadText(row, "PostalCode"),
            Telephone = ReadText(row, "Telephone"),
            Mobile = ReadText(row, "Mobile"),
            Email = ReadText(row, "Email"),
            Website = ReadText(row, "Website"),
            Remarks = ReadText(row, "Remarks"),
            Active = true
        };
    }

    private DateTime? ReadDate(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber)
    {
        var value = ReadText(row, target);
        if (value.Length == 0)
            return null;

        if (DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out var result)
            || DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out result))
        {
            return result.Date;
        }

        AddIssue(rowNumber, $"{target} must be a valid date.");
        return null;
    }

    private ProductCategory BuildProductCategory(IReadOnlyDictionary<string, string> row, int rowNumber)
    {
        var name = ReadRequiredText(row, "ProductCategoryName", rowNumber);
        var incomeTypeId = ResolveLookup(
            row, "IncomeTypeName", rowNumber, IncomeTypes,
            item => item.IncomeTypeName, item => item.IncomeTypeId, required: true);
        var markup = ReadNullableDecimal(row, "MarkupPercentage", rowNumber);
        return new ProductCategory
        {
            ProductCategoryName = name,
            IncomeTypeId = incomeTypeId,
            UOM = ReadText(row, "UOM"),
            MarkupPercentage = markup,
            Remarks = ReadText(row, "Remarks"),
            Active = true
        };
    }

    private AssetCategory BuildAssetCategory(IReadOnlyDictionary<string, string> row, int rowNumber)
    {
        var name = ReadRequiredText(row, "CategoryName", rowNumber);
        var displayOrder = ReadInteger(row, "DisplayOrder", rowNumber) ?? 0;
        var depreciationRate = ReadDecimal(row, "DefaultDepreciationRate", rowNumber) ?? 0m;
        var usefulLife = ReadInteger(row, "DefaultUsefulLifeYears", rowNumber, required: false);
        var isCurrent = ReadBoolean(row, "IsCurrentAsset", rowNumber) ?? false;
        var isDepreciable = ReadBoolean(row, "IsDepreciable", rowNumber) ?? true;
        return new AssetCategory
        {
            CategoryName = name ?? string.Empty,
            DisplayOrder = displayOrder,
            IsCurrentAsset = isCurrent,
            DefaultDepreciationRate = depreciationRate,
            DefaultUsefulLifeYears = usefulLife,
            IsDepreciable = isDepreciable,
            BalanceSheetSection = ReadText(row, "BalanceSheetSection"),
            Remarks = ReadText(row, "Remarks"),
            Active = true
        };
    }

    private long ResolveLookup<T>(
        IReadOnlyDictionary<string, string> row,
        string header,
        int rowNumber,
        IReadOnlyList<T> options,
        Func<T, string?> getName,
        Func<T, long> getId,
        bool required)
    {
        var name = ReadText(row, header);
        if (string.IsNullOrWhiteSpace(name))
        {
            if (required)
                AddIssue(rowNumber, $"{header} is required.");
            return 0;
        }

        var matches = options
            .Where(item => string.Equals(getName(item)?.Trim(), name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count == 1)
            return getId(matches[0]);

        AddIssue(rowNumber, matches.Count == 0
            ? $"'{name}' does not match an existing active {header}."
            : $"'{name}' matches more than one active {header}; use a unique lookup value.");
        return 0;
    }

    private HashSet<string> GetExistingKeys()
    {
        IEnumerable<object> existing = SelectedType switch
        {
            MasterDataType.BusinessSectors => ExistingBusinessSectors.Cast<object>(),
            MasterDataType.Clients => ExistingClients.Cast<object>(),
            MasterDataType.Businesses => ExistingBusinesses.Cast<object>(),
            MasterDataType.Banks => ExistingBanks.Cast<object>(),
            MasterDataType.ProductCategories => ExistingProductCategories.Cast<object>(),
            MasterDataType.AssetCategories => ExistingAssetCategories.Cast<object>(),
            MasterDataType.ExpenseTypes => ExistingExpenseTypes.Cast<object>(),
            MasterDataType.ExpenseItems => ExistingExpenseItems.Cast<object>(),
            MasterDataType.LoanTypes => ExistingLoanTypes.Cast<object>(),
            _ => []
        };
        return existing.Select(GetDuplicateKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static string GetDuplicateKey(object entity) =>
        entity switch
        {
            BusinessSector item => Normalize(item.BusinessSectorName),
            Client item => Normalize(item.IDNumber),
            Business item => $"{item.ClientId}|{Normalize(item.BusinessName)}",
            Bank item => Normalize(item.BankName),
            ProductCategory item => $"{item.IncomeTypeId}|{Normalize(item.ProductCategoryName)}",
            AssetCategory item => Normalize(item.CategoryName),
            ExpenseType item => Normalize(item.ExpenseTypeName),
            ExpenseItems item => Normalize(item.ExpenseItemName),
            LoanType item => Normalize(item.LoanTypeName),
            _ => throw new InvalidOperationException($"Unsupported master-data record type {entity.GetType().Name}.")
        };

    private static string GetRecordName(object entity) =>
        entity switch
        {
            BusinessSector item => item.BusinessSectorName ?? string.Empty,
            Client item => item.FullName ?? string.Empty,
            Business item => item.BusinessName ?? string.Empty,
            Bank item => item.BankName,
            ProductCategory item => item.ProductCategoryName ?? string.Empty,
            AssetCategory item => item.CategoryName,
            ExpenseType item => item.ExpenseTypeName ?? string.Empty,
            ExpenseItems item => item.ExpenseItemName ?? string.Empty,
            LoanType item => item.LoanTypeName ?? string.Empty,
            _ => string.Empty
        };

    private static string GetDuplicateMessage(object entity) =>
        entity is Client
            ? "Client ID/passport number already exists; this row was skipped."
            : entity is Business
                ? "This business name already exists for the selected client; this row was skipped."
            : $"A matching {entity.GetType().Name} record already exists; this row was skipped.";

    private static IReadOnlyList<MasterImportField> GetFields(string type) =>
        type switch
        {
            MasterDataType.BusinessSectors =>
            [
                new("BusinessSectorName", "Business sector name", true),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.Clients =>
            [
                new("FullName", "Client name", true, ["ClientName", "Name"]),
                new("IDNumber", "ID/passport number", true, ["ClientIDNumber", "PassportNumber"]),
                new("ClientTypeName", "Client type", true, ["ClientType", "ClientCategory"]),
                new("GenderName", "Gender", false, ["Gender"]),
                new("RaceName", "Race", false, ["Race"]),
                new("SA_ID", "South African ID", false),
                new("Telephone", "Telephone", false),
                new("Mobile", "Mobile", false),
                new("Email", "Email", false),
                new("FaxNumber", "Fax number", false),
                new("Address_Street", "Street address", false),
                new("Address_Surburb", "Suburb", false),
                new("Address_CityTown", "City/town", false),
                new("ProvinceName", "Province", false, ["Province", "Region"]),
                new("Address_Postal", "Postal address", false),
                new("Address_PostalLocation", "Postal location", false),
                new("Address_PostalCity", "Postal city", false),
                new("Address_PostalCode", "Postal code", false),
                new("Country", "Country", false),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.Businesses =>
            [
                new("BusinessName", "Business name", true, ["Name"]),
                new("BusinessSectorName", "Business sector", true, ["SectorName", "Sector"]),
                new("ClientName", "Owner/client name", false, ["OwnerName", "Client"]),
                new("ClientIDNumber", "Owner/client ID number", false, ["IDNumber", "OwnerIDNumber"]),
                new("BusinessCode", "Business code", false),
                new("IsRegistered", "Registered", false),
                new("IsVATRegistered", "VAT registered", false),
                new("IsBEE_Exempt", "BEE exempt", false),
                new("RegisteredDate", "Registered date", false),
                new("CKNumber", "Registration number", false),
                new("ContactPerson", "Contact person", false),
                new("Street_Address", "Street address", false),
                new("Surburb", "Suburb", false),
                new("CityTown", "City/town", false),
                new("ProvinceName", "Province", false, ["Province", "Region"]),
                new("Country", "Country", false),
                new("Postal_Address", "Postal address", false),
                new("Postal_CityTown", "Postal city/town", false),
                new("PostalCode", "Postal code", false),
                new("Telephone", "Telephone", false),
                new("Mobile", "Mobile", false),
                new("Email", "Email", false),
                new("Website", "Website", false),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.Banks =>
            [
                new("BankName", "Bank/funder name", true, ["Name"]),
                new("ShortName", "Short name", false),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.ProductCategories =>
            [
                new("ProductCategoryName", "Product/service category", true, ["CategoryName", "Name"]),
                new("IncomeTypeName", "Income type", true, ["IncomeType", "RevenueType"]),
                new("UOM", "Unit of measure", false),
                new("MarkupPercentage", "Markup percentage", false),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.AssetCategories =>
            [
                new("CategoryName", "Asset category name", true, ["AssetCategoryName", "Name"]),
                new("DisplayOrder", "Display order", false),
                new("IsCurrentAsset", "Current asset", false),
                new("DefaultDepreciationRate", "Default depreciation rate", false),
                new("DefaultUsefulLifeYears", "Default useful life (years)", false),
                new("IsDepreciable", "Depreciable", false),
                new("BalanceSheetSection", "Balance sheet section", false),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.ExpenseTypes =>
            [
                new("ExpenseTypeName", "Expense type name", true, ["Name"]),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.ExpenseItems =>
            [
                new("ExpenseItemName", "Expense item name", true, ["Name"]),
                new("Remarks", "Remarks", false)
            ],
            MasterDataType.LoanTypes =>
            [
                new("LoanTypeName", "Loan type name", true, ["Name"]),
                new("ShortName", "Short name", false),
                new("Remarks", "Remarks", false)
            ],
            _ => []
        };

    private string ReadText(IReadOnlyDictionary<string, string> row, string target)
    {
        if (!ColumnMappings.TryGetValue(target, out var sourceHeader))
            return string.Empty;

        var match = row.FirstOrDefault(item =>
            string.Equals(item.Key, sourceHeader, StringComparison.OrdinalIgnoreCase));
        return match.Key is null ? string.Empty : match.Value.Trim();
    }

    private void AutoMapColumns()
    {
        ColumnMappings.Clear();
        if (ImportTable is null)
            return;

        foreach (var field in Fields)
        {
            var aliases = new[] { field.Name }.Concat(field.Aliases ?? []);
            var header = ImportTable.Headers.FirstOrDefault(candidate =>
                aliases.Any(alias => NormalizeHeader(alias) == NormalizeHeader(candidate)));
            if (header is not null)
                ColumnMappings[field.Name] = header;
        }
    }

    private string GetSelectedColumn(string target) =>
        ColumnMappings.TryGetValue(target, out var value) ? value : string.Empty;

    private void SetColumnMapping(string target, ChangeEventArgs args)
    {
        var value = args.Value?.ToString();
        if (string.IsNullOrWhiteSpace(value))
            ColumnMappings.Remove(target);
        else
            ColumnMappings[target] = value;

        ResetPreview();
        ErrorMessage = null;
        StatusMessage = null;
    }

    private string? ReadRequiredText(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber)
    {
        var value = ReadText(row, target);
        if (string.IsNullOrWhiteSpace(value))
        {
            AddIssue(rowNumber, $"{target} is required.");
            return null;
        }

        return value;
    }

    private decimal? ReadNullableDecimal(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber)
    {
        var value = ReadText(row, target);
        if (value.Length == 0)
            return null;

        if (decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out var result)
            || decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out result))
        {
            return result;
        }

        AddIssue(rowNumber, $"{target} must be a valid number.");
        return null;
    }

    private decimal? ReadDecimal(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber)
    {
        var value = ReadNullableDecimal(row, target, rowNumber);
        if (value < 0m)
            AddIssue(rowNumber, $"{target} cannot be negative.");
        return value;
    }

    private int? ReadInteger(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber,
        bool required = false)
    {
        var value = ReadText(row, target);
        if (value.Length == 0)
        {
            if (required)
                AddIssue(rowNumber, $"{target} is required.");
            return null;
        }

        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result))
            return result;

        AddIssue(rowNumber, $"{target} must be a whole number.");
        return null;
    }

    private bool? ReadBoolean(
        IReadOnlyDictionary<string, string> row,
        string target,
        int rowNumber)
    {
        var value = ReadText(row, target);
        if (value.Length == 0)
            return null;

        if (bool.TryParse(value, out var result))
            return result;

        switch (value.ToLowerInvariant())
        {
            case "yes":
            case "y":
            case "1":
                return true;
            case "no":
            case "n":
            case "0":
                return false;
            default:
                AddIssue(rowNumber, $"{target} must be true/false, yes/no, or 1/0.");
                return null;
        }
    }

    private async Task ImportAsync()
    {
        if (!CanImport)
        {
            ErrorMessage = "Validate a clean file before importing.";
            return;
        }

        IsSaving = true;
        ErrorMessage = null;
        StatusMessage = null;
        var imported = 0;
        var total = PreparedRecords.Count;
        var duplicateCount = SkippedDuplicates.Count;
        var invalidCount = SkipInvalidRows ? ImportIssues.Count : 0;
        try
        {
            foreach (var record in PreparedRecords)
            {
                if (!await SaveRecordAsync(record.Entity))
                    throw new InvalidOperationException($"The repository declined to save '{record.Name}'.");
                imported++;
            }

            ResetFile();
            StatusMessage =
                $"Imported {imported:N0} {SelectedTemplate.Label.ToLowerInvariant()} record(s); skipped {duplicateCount + invalidCount:N0} duplicate or invalid row(s).";
            ToastService.ShowSuccess(StatusMessage, "Import complete");
            if (!await LoadSelectedCatalogAsync())
            {
                IsRefreshRequired = true;
                ErrorMessage = "The records were imported, but current lookup data could not be refreshed. Reload the page before importing again.";
                ToastService.ShowWarning(ErrorMessage, "Import completed with a refresh issue");
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(
                exception,
                "Master-data import of type {ImportType} stopped after {ImportedCount} of {TotalCount} records",
                SelectedType,
                imported,
                total);
            ErrorMessage = imported == 0
                ? $"Import failed before any records were saved: {exception.Message}"
                : $"Import stopped after saving {imported:N0} of {total:N0} records. Reload the current master data before retrying. Error: {exception.Message}";
            ToastService.ShowError(ErrorMessage, "Master-data import failed");
            if (imported > 0)
            {
                IsRefreshRequired = true;
                ResetPreview();
            }
        }
        finally
        {
            IsSaving = false;
        }
    }

    private Task<bool> SaveRecordAsync(object entity) =>
        entity switch
        {
            BusinessSector item => BusinessSectorRepository.SaveAsync(item),
            Client item => ClientRepository.SaveAsync(item),
            Business item => BusinessRepository.SaveAsync(item),
            Bank item => BankRepository.SaveAsync(item),
            ProductCategory item => ProductCategoryRepository.SaveAsync(item),
            AssetCategory item => AssetCategoryRepository.SaveAsync(item),
            ExpenseType item => ExpenseTypeRepository.SaveAsync(item),
            ExpenseItems item => ExpenseItemRepository.SaveAsync(item),
            LoanType item => LoanTypeRepository.SaveAsync(item),
            _ => throw new InvalidOperationException($"Unsupported master-data record type {entity.GetType().Name}.")
        };

    private async Task ReloadMasterDataAsync()
    {
        if (await LoadSelectedCatalogAsync())
        {
            ResetFile();
            StatusMessage = "Current master data reloaded. Choose the file again to validate and retry.";
        }
    }

    private void ResetFile()
    {
        ImportTable = null;
        FileName = null;
        ErrorMessage = null;
        StatusMessage = null;
        ResetPreview();
    }

    private void ResetPreview()
    {
        PreparedRecords.Clear();
        ImportIssues.Clear();
        SkippedDuplicates.Clear();
        IsPreviewReady = false;
    }

    private void AddIssue(int rowNumber, string message) =>
        ImportIssues.Add(new(rowNumber, message));

    private static string Normalize(string? value) =>
        (value ?? string.Empty).Trim().ToUpperInvariant();

    private static string NormalizeHeader(string value) =>
        new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static class MasterDataType
    {
        public const string BusinessSectors = "BusinessSectors";
        public const string Clients = "Clients";
        public const string Businesses = "Businesses";
        public const string Banks = "Banks";
        public const string ProductCategories = "ProductCategories";
        public const string AssetCategories = "AssetCategories";
        public const string ExpenseTypes = "ExpenseTypes";
        public const string ExpenseItems = "ExpenseItems";
        public const string LoanTypes = "LoanTypes";
    }

    private sealed record MasterDataTemplate(string Type, string Label, string Url);
    private sealed record MasterImportField(
        string Name,
        string Label,
        bool Required,
        string[]? Aliases = null);
    private sealed record PreparedMasterRecord(int RowNumber, string Name, object Entity);
    private sealed record ImportIssue(int RowNumber, string Message);
    private sealed record SkippedDuplicate(int RowNumber, string Message);
}
