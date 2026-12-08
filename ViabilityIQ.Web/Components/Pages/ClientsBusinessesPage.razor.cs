using Microsoft.AspNetCore.Components;
using ViabilityIQ.Application.Dtos;
using ViabilityIQ.Application.Interfaces;
using ViabilityIQ.Shared.DataModels;
using ViabilityIQ.Shared.SharedModels;
using ViabilityIQ.Web.Components.CommonComponents;
using ViabilityIQ.Web.Components.Pages.PageFormComponents;
using ViabilityIQ.Web.Services;

namespace ViabilityIQ.Web.Components.Pages;

public partial class ClientsBusinessesPage
{
    [Inject] private IReadOnlyRepository<ClientDto, long> ClientRepository { get; set; } = default!;
    [Inject] private IReadOnlyRepository<BusinessDto, long> BusinessRepository { get; set; } = default!;
    [Inject] private OffCanvasStateService OffcanvasService { get; set; } = default!;
    [Inject] private ToastService Toast { get; set; } = default!;
    [Inject] private ISessionService SessionService { get; set; } = default!;
    [Inject] private ILogger<ClientsBusinessesPage> Logger { get; set; } = default!;

    private List<ClientDto> _clients = [];
    private List<BusinessDto> _businesses = [];
    private bool _isLoading = true;
    private string? _loadError;
    private string _searchText = string.Empty;
    private readonly HashSet<long> _expandedClientIds = [];
    private const int DefaultPageSize = 10;
    private static readonly int[] PageSizeOptions = [10, 25, 50];
    private int _pageSize = DefaultPageSize;
    private int _currentPage = 1;
    private int _totalItemCount;
    private int _loadRequestId;
    private int TotalItemCount => _totalItemCount;
    private int TotalPages => Math.Max(1, (int)Math.Ceiling(_totalItemCount / (double)_pageSize));
    private int StartRecordIndex => _totalItemCount == 0 ? 0 : ((_currentPage - 1) * _pageSize) + 1;
    private int EndRecordIndex => Math.Min(_currentPage * _pageSize, _totalItemCount);
    private List<ClientWorkspaceItem> PageClients => string.IsNullOrWhiteSpace(_searchText)
        ? VisibleClients
        : VisibleClients.Skip((_currentPage - 1) * _pageSize).Take(_pageSize).ToList();

    private List<ClientWorkspaceItem> VisibleClients
    {
        get
        {
            var businessesByClient = _businesses
                .GroupBy(business => business.ClientId)
                .ToDictionary(group => group.Key, group => group.OrderBy(item => item.BusinessName).ToList());
            var knownClientIds = _clients.Select(client => client.ClientId).ToHashSet();
            var items = _clients
                .OrderBy(client => client.Client)
                .Select(client => new ClientWorkspaceItem(
                    client.ClientId,
                    client.Client ?? "Unnamed client",
                    client.Active,
                    client,
                    businessesByClient.GetValueOrDefault(client.ClientId) ?? []))
                .ToList();

            items.AddRange(_businesses
                .Where(business => !knownClientIds.Contains(business.ClientId))
                .GroupBy(business => business.ClientId)
                .Select(group => new ClientWorkspaceItem(
                    group.Key,
                    group.Select(item => item.Client).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
                        ?? "Client details unavailable",
                    false,
                    null,
                    group.OrderBy(item => item.BusinessName).ToList())));

            if (string.IsNullOrWhiteSpace(_searchText))
                return items;

            return items.Where(item =>
                    item.ClientName.Contains(_searchText, StringComparison.OrdinalIgnoreCase)
                    || item.Businesses.Any(business =>
                        business.BusinessName?.Contains(_searchText, StringComparison.OrdinalIgnoreCase) == true))
                .ToList();
        }
    }

    protected override Task OnInitializedAsync() => LoadWorkspaceAsync();

    private async Task HandleSearchChangedAsync()
    {
        _currentPage = 1;
        await LoadWorkspaceAsync();
    }

    private async Task ChangePageAsync(int page)
    {
        if (page < 1 || page > TotalPages || page == _currentPage)
            return;

        _currentPage = page;
        if (string.IsNullOrWhiteSpace(_searchText))
            await LoadWorkspaceAsync();
    }

    private async Task ChangePageSizeAsync(ChangeEventArgs args)
    {
        if (!int.TryParse(args.Value?.ToString(), out var pageSize)
            || !PageSizeOptions.Contains(pageSize))
        {
            return;
        }

        _pageSize = pageSize;
        _currentPage = 1;
        await LoadWorkspaceAsync();
    }

    private bool IsClientExpanded(long clientId) => _expandedClientIds.Contains(clientId);

    private void ToggleClient(long clientId)
    {
        if (!_expandedClientIds.Add(clientId))
            _expandedClientIds.Remove(clientId);
    }

    private static string GetPortfolioPreview(List<BusinessDto> businesses) =>
        string.Join(", ", businesses.Take(2).Select(item => item.BusinessName ?? "Unnamed business"));

    private async Task LoadWorkspaceAsync()
    {
        var loadRequestId = ++_loadRequestId;
        var searchText = _searchText.Trim();
        var pageNumber = _currentPage;
        var pageSize = _pageSize;
        var isSearching = !string.IsNullOrWhiteSpace(searchText);
        _isLoading = true;
        _loadError = null;
        try
        {
            List<ClientDto> clients;
            List<BusinessDto> businesses;
            int totalItemCount;

            if (!isSearching)
            {
                var clientPage = await ClientRepository.GetPageAsync(new DataTableQuery
                {
                    PageNumber = pageNumber,
                    PageSize = pageSize,
                    SortField = nameof(ClientDto.Client)
                });
                clients = clientPage.Items.ToList();
                totalItemCount = clientPage.TotalCount;
                businesses = await LoadBusinessesForClientsAsync(clients.Select(client => client.ClientId));
            }
            else
            {
                var clientMatches = await LoadAllMatchingPagesAsync(ClientRepository, new DataTableQuery
                {
                    PageNumber = 1,
                    PageSize = 500,
                    SearchText = searchText,
                    SearchFields = [nameof(ClientDto.Client)],
                    SortField = nameof(ClientDto.Client)
                });
                var businessMatches = await LoadAllMatchingPagesAsync(BusinessRepository, new DataTableQuery
                {
                    PageNumber = 1,
                    PageSize = 500,
                    SearchText = searchText,
                    SearchFields = [nameof(BusinessDto.BusinessName)],
                    SortField = nameof(BusinessDto.BusinessName)
                });

                var matchingClientIds = clientMatches.Select(client => client.ClientId)
                    .Concat(businessMatches.Select(business => business.ClientId))
                    .Distinct()
                    .ToHashSet();
                var matchedClientIds = clientMatches.Select(client => client.ClientId).ToHashSet();
                var clientsFromBusinessMatches = await Task.WhenAll(
                    matchingClientIds.Where(clientId => !matchedClientIds.Contains(clientId))
                        .Select(clientId => ClientRepository.GetFirstOrDefaultAsync(
                            nameof(ClientDto.ClientId), clientId)));

                clients = clientMatches
                    .Concat(clientsFromBusinessMatches.OfType<ClientDto>())
                    .DistinctBy(client => client.ClientId)
                    .ToList();
                businesses = await LoadBusinessesForClientsAsync(clients.Select(client => client.ClientId));

                var knownClientIds = clients.Select(client => client.ClientId).ToHashSet();
                businesses.AddRange(businessMatches.Where(business => !knownClientIds.Contains(business.ClientId)));
                totalItemCount = clients.Count + businesses
                    .Where(business => !knownClientIds.Contains(business.ClientId))
                    .Select(business => business.ClientId)
                    .Distinct()
                    .Count();
            }

            if (loadRequestId != _loadRequestId)
                return;

            _clients = clients;
            _businesses = businesses;
            _totalItemCount = isSearching ? VisibleClients.Count : totalItemCount;
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Unable to load the clients and businesses workspace.");
            if (loadRequestId == _loadRequestId)
                _loadError = "Clients and businesses could not be loaded. Please retry.";
        }
        finally
        {
            if (loadRequestId == _loadRequestId)
                _isLoading = false;
        }
    }

    private async Task<List<BusinessDto>> LoadBusinessesForClientsAsync(IEnumerable<long> clientIds)
    {
        var businesses = new System.Collections.Concurrent.ConcurrentBag<BusinessDto>();
        await Parallel.ForEachAsync(
            clientIds.Distinct(),
            new ParallelOptions { MaxDegreeOfParallelism = 8 },
            async (clientId, _) =>
            {
                var clientBusinesses = await BusinessRepository.GetListByIdAsync(
                    nameof(BusinessDto.ClientId), clientId);
                foreach (var business in clientBusinesses)
                    businesses.Add(business);
            });

        return businesses.OrderBy(business => business.BusinessName).ToList();
    }

    private static async Task<List<TItem>> LoadAllMatchingPagesAsync<TItem>(
        IReadOnlyRepository<TItem, long> repository,
        DataTableQuery query)
        where TItem : class
    {
        var firstPage = await repository.GetPageAsync(query);
        var items = firstPage.Items.ToList();
        var pageCount = (int)Math.Ceiling(firstPage.TotalCount / (double)query.PageSize);

        for (var pageNumber = 2; pageNumber <= pageCount; pageNumber++)
        {
            var page = await repository.GetPageAsync(new DataTableQuery
            {
                PageNumber = pageNumber,
                PageSize = query.PageSize,
                SearchText = query.SearchText,
                SearchFields = query.SearchFields,
                SortField = query.SortField,
                SortDescending = query.SortDescending,
                Filters = query.Filters
            });
            items.AddRange(page.Items);
        }

        return items;
    }

    private Task OpenNewClientAndBusinessAsync() =>
        OffcanvasService.ShowAsync(new CanvasRequest
        {
            Title = "Register client and first business",
            Width = 700,
            ComponentType = typeof(ClientBusinessFormComponent),
            ResultCallback = HandleFormResultAsync
        });

    private Task OpenClientAsync(long clientId) =>
        OffcanvasService.ShowAsync(new CanvasRequest
        {
            Title = "Modify client details",
            Width = 600,
            ComponentType = typeof(ClientFormComponent),
            Parameters = new Dictionary<string, object> { ["ClientId"] = clientId },
            ResultCallback = HandleFormResultAsync
        });

    private Task OpenBusinessAsync(long businessId, long? initialClientId = null)
    {
        var parameters = new Dictionary<string, object> { ["BusinessId"] = businessId };
        if (businessId == 0 && initialClientId.HasValue)
            parameters["InitialClientId"] = initialClientId.Value;

        return OffcanvasService.ShowAsync(new CanvasRequest
        {
            Title = businessId == 0 ? "Add business" : "Modify business details",
            Width = 650,
            ComponentType = typeof(BusinessFormComponent),
            Parameters = parameters,
            ResultCallback = HandleFormResultAsync
        });
    }

    private Task StartAssessmentAsync(long businessId) =>
        OffcanvasService.ShowAsync(new CanvasRequest
        {
            Title = "Start assessment",
            Width = 500,
            ComponentType = typeof(AssessmentsFormComponent),
            Parameters = new Dictionary<string, object>
            {
                ["AssessmentId"] = 0L,
                ["InitialBusinessId"] = businessId
            },
            ResultCallback = HandleFormResultAsync
        });

    private async Task HandleFormResultAsync(SaveResult result)
    {
        if (result.Success)
        {
            Toast.ShowSuccess(result.Message, SessionService.AppTitle);
            await LoadWorkspaceAsync();
        }
        else if (!result.Cancelled)
        {
            Toast.ShowError(result.Message, SessionService.AppTitle);
        }

        await InvokeAsync(StateHasChanged);
    }

    private sealed record ClientWorkspaceItem(
        long ClientId,
        string ClientName,
        bool IsActive,
        ClientDto? Client,
        List<BusinessDto> Businesses);
}
