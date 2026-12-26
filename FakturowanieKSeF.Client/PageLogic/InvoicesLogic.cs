using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using FakturowanieKSeF.Client;
using FakturowanieKSeF.Client.Components;
using FakturowanieKSeF.Client.Services;
using FakturowanieKSeF.Contracts;
using FakturowanieKSeF.Contracts.Calculation;
using FakturowanieKSeF.Contracts.Dtos;
using MudBlazor;

namespace FakturowanieKSeF.Client.PageLogic;

/// <summary>
/// Logika strony „Invoices” wspólna dla obu szat graficznych (D61): ładowanie i zapis danych, walidacja, wywołania API.
/// Widoki <c>Skins/Ksiegowa/Invoices.razor</c> i <c>Skins/Klasyczna/Invoices.razor</c> dziedziczą po tej klasie i różnią się tylko wyglądem.
/// </summary>
public abstract class InvoicesLogic : ComponentBase
{
    [Inject] protected ApiClient Api { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Inject] protected CompanyContext Ctx { get; set; } = default!;
    [Inject] protected IJSRuntime JS { get; set; } = default!;

    protected override async Task OnInitializedAsync() => await Ctx.EnsureLoadedAsync();

    // Filtry w adresie strony - można je zapisać w zakładkach i wracać przyciskiem „wstecz”
    [SupplyParameterFromQuery(Name = "status")] public string? Status { get; set; }
    [SupplyParameterFromQuery(Name = "q")] public string? Q { get; set; }
    [SupplyParameterFromQuery(Name = "payment")] public string? Payment { get; set; }
    [SupplyParameterFromQuery(Name = "from")] public DateOnly? From { get; set; }
    [SupplyParameterFromQuery(Name = "to")] public DateOnly? To { get; set; }
    [SupplyParameterFromQuery(Name = "page")] public int? PageNumber { get; set; }

    protected PagedResult<InvoiceListItemDto>? data;
    protected ApiProblem? problem;

    protected override Task OnParametersSetAsync() => LoadAsync();

    protected bool importing;
    protected SyncResultDto? importResult;

    /// <summary>Import faktur sprzedażowych wystawionych poza aplikacją (D44).</summary>
    protected async Task ImportAsync()
    {
        importing = true;
        importResult = null;
        var result = await Api.PostAsync<SyncResultDto>("api/invoices/import-from-ksef", new { });
        importing = false;
        problem = result.Problem;
        importResult = result.Value;
        if (importResult is not null) await LoadAsync();
    }

    protected async Task LoadAsync()
    {
        var query = new List<string> { $"page={PageNumber ?? 1}", "pageSize=20" };
        if (!string.IsNullOrEmpty(Status)) query.Add($"status={Status}");
        if (!string.IsNullOrEmpty(Payment)) query.Add($"payment={Payment}");
        if (!string.IsNullOrWhiteSpace(Q)) query.Add($"q={Uri.EscapeDataString(Q)}");
        if (From is not null) query.Add($"from={From:yyyy-MM-dd}");
        if (To is not null) query.Add($"to={To:yyyy-MM-dd}");

        var result = await Api.GetAsync<PagedResult<InvoiceListItemDto>>($"api/invoices?{string.Join('&', query)}");
        problem = result.Problem;
        data = result.Value ?? new PagedResult<InvoiceListItemDto>([], 0, 1, 20);
        // Zaznaczenie dotyczy tylko widocznej strony listy
        selected = data.Items.Where(i => selected.Any(s => s.Id == i.Id)).ToHashSet();
    }

    // ---------------- Szata księgowa (D61): zaznaczanie wierszy i akcje paska narzędzi ----------------

    protected HashSet<InvoiceListItemDto> selected = [];
    protected bool sending;
    protected string? bulkMessage;

    /// <summary>Jedna zaznaczona faktura (akcje na pojedynczym dokumencie: PDF, korekta, podobna).</summary>
    protected InvoiceListItemDto? Single => selected.Count == 1 ? selected.First() : null;

    /// <summary>Zaznaczone faktury, które można wysłać do KSeF: szkice i odrzucone (bez proform), tak jak na stronie faktury.</summary>
    protected List<InvoiceListItemDto> Sendable => selected
        .Where(i => i.Kind != InvoiceKind.Proforma && i.Status is InvoiceStatus.Draft or InvoiceStatus.Rejected)
        .OrderBy(i => i.IssueDate).ThenBy(i => i.Id).ToList();

    protected bool CanCorrect => Single is { Kind: InvoiceKind.Vat, Status: InvoiceStatus.Accepted };

    protected bool CanCopy => Single is { Kind: InvoiceKind.Vat };

    /// <summary>Suma brutto zaznaczonych osobno dla każdej waluty (kwot w różnych walutach się nie sumuje).</summary>
    protected IEnumerable<(string Currency, decimal Gross)> SelectedTotals => selected
        .GroupBy(i => i.Currency).OrderBy(g => g.Key == "PLN" ? 0 : 1).ThenBy(g => g.Key)
        .Select(g => (g.Key, g.Sum(i => i.TotalGross)));

    protected void OnSelectionChanged(HashSet<InvoiceListItemDto> items)
    {
        selected = items;
        bulkMessage = null;
    }

    /// <summary>
    /// Wysyłka zaznaczonych do KSeF - po kolei, każda przez ten sam endpoint co na stronie faktury
    /// (z wersją rekordu, więc faktura zmieniona w międzyczasie nie zostanie wysłana w starej postaci).
    /// </summary>
    protected async Task SendSelectedAsync()
    {
        var items = Sendable;
        if (items.Count == 0) return;
        var question = items.Count == 1
            ? $"Wysłać fakturę {items[0].Number} do KSeF (środowisko testowe)? Po przyjęciu nie będzie można jej zmienić."
            : $"Wysłać {items.Count} faktury do KSeF (środowisko testowe)? Po przyjęciu nie będzie można ich zmienić.";
        if (!await JS.InvokeAsync<bool>("confirm", question)) return;

        sending = true;
        problem = null;
        var sent = 0;
        foreach (var item in items)
        {
            var invoice = await Api.GetAsync<InvoiceDto>($"api/invoices/{item.Id}");
            var result = invoice.Value is { } i
                ? await Api.PostAsync<InvoiceDto>($"api/invoices/{item.Id}/send", new SendInvoiceRequest { Version = i.Version })
                : new ApiResult<InvoiceDto> { Problem = invoice.Problem };
            if (result.Value is not null) sent++;
            else
            {
                problem = result.Problem;
                break;
            }
        }
        sending = false;
        bulkMessage = sent > 0 ? $"Wysłano do KSeF: {sent} z {items.Count}. Status zaktualizuje się po odpowiedzi KSeF." : null;
        selected = [];
        await LoadAsync();
    }

    protected Task OnSearchChanged(string? value)
    {
        Q = value;
        return ApplyFiltersAsync();
    }

    protected Task OnPaymentChanged(string? value)
    {
        Payment = string.IsNullOrEmpty(value) ? null : value;
        return ApplyFiltersAsync();
    }

    protected Task OnDateChanged(DateTime? value, bool from)
    {
        var date = value is { } d ? DateOnly.FromDateTime(d) : (DateOnly?)null;
        if (from) From = date; else To = date;
        return ApplyFiltersAsync();
    }

    protected static DateTime? ToDateTime(DateOnly? d) => d?.ToDateTime(TimeOnly.MinValue);

    protected Task ApplyFiltersAsync()
    {
        PageNumber = 1;
        UpdateUrl();
        return Task.CompletedTask;
    }

    protected Task GoToPageAsync(int number)
    {
        PageNumber = number;
        UpdateUrl();
        return Task.CompletedTask;
    }

    protected static readonly (string Value, string Label)[] StatusTabs =
    [
        ("", "Wszystkie"),
        (nameof(InvoiceStatus.Draft), "Szkice"),
        (nameof(InvoiceStatus.Pending), "Wysłane"),
        (nameof(InvoiceStatus.Accepted), "W KSeF"),
        (nameof(InvoiceStatus.Rejected), "Odrzucone")
    ];

    protected bool HasFilters => !string.IsNullOrEmpty(Status) || !string.IsNullOrEmpty(Payment) || !string.IsNullOrWhiteSpace(Q) || From is not null || To is not null;

    protected Task SetStatusAsync(string value)
    {
        Status = value.Length == 0 ? null : value;
        return ApplyFiltersAsync();
    }

    protected void Open(int id) => Navigation.NavigateTo($"faktury/{id}");

    protected void UpdateUrl()
    {
        var url = Navigation.GetUriWithQueryParameters(new Dictionary<string, object?>
        {
            ["status"] = string.IsNullOrEmpty(Status) ? null : Status,
            ["payment"] = string.IsNullOrEmpty(Payment) ? null : Payment,
            ["q"] = string.IsNullOrWhiteSpace(Q) ? null : Q,
            ["from"] = From?.ToString("yyyy-MM-dd"),
            ["to"] = To?.ToString("yyyy-MM-dd"),
            ["page"] = PageNumber is > 1 ? PageNumber : null
        });
        Navigation.NavigateTo(url);
    }

    // Szata klasyczna: wyszukiwanie przy pisaniu z opóźnieniem 300 ms (pole Bootstrap z @bind:after)
    protected CancellationTokenSource? debounce;

    protected async Task SearchAsync()
    {
        debounce?.Cancel();
        debounce = new CancellationTokenSource();
        try { await Task.Delay(300, debounce.Token); } catch (TaskCanceledException) { return; }
        await ApplyFiltersAsync();
    }
}
