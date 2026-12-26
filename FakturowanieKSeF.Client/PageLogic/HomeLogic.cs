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
/// Logika strony „Home” wspólna dla obu szat graficznych (D61): ładowanie i zapis danych, walidacja, wywołania API.
/// Widoki <c>Skins/Ksiegowa/Home.razor</c> i <c>Skins/Klasyczna/Home.razor</c> dziedziczą po tej klasie i różnią się tylko wyglądem.
/// </summary>
public abstract class HomeLogic : ComponentBase
{
    [Inject] protected ApiClient Api { get; set; } = default!;
    [Inject] protected CompanyContext Ctx { get; set; } = default!;

    /// <summary>Zadanie „do zrobienia”: ikona klasyczna (nazwa z Icon.razor + klasa koloru) i ikona MudBlazor z kolorem.</summary>
    protected sealed record Todo(string Icon, string IconCss, string MudIcon, Color Color, string Title, string Detail, string Action, string Href, bool Primary = false);

    protected static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    protected bool loading = true;
    protected CompanyDto? company;
    protected PaymentsSummaryDto? payments;
    protected DashboardDto? dashboard;
    protected ReceivedSyncStatusDto? sync;
    protected MonthlyTotalsDto? current, previous;
    // Szata klasyczna: mini-wykresy (sparkline) przy kafelkach sprzedaży i kosztów
    protected IReadOnlyList<decimal> salesTrend = [], costsTrend = [];
    protected List<(string label, InvoiceStatus status, int count)> counters = [];
    protected readonly List<Todo> todos = [];

    protected static string Today => DateTime.Today.ToString("dddd, d MMMM yyyy", Pl);

    protected override async Task OnInitializedAsync()
    {
        await Ctx.EnsureLoadedAsync();
        company = (await Api.GetAsync<CompanyDto>("api/company")).Value;

        if (company is not null)
        {
            (string, InvoiceStatus)[] statuses =
            [
                ("Szkice", InvoiceStatus.Draft),
                ("Oczekujące w KSeF", InvoiceStatus.Pending),
                ("Przyjęte w KSeF", InvoiceStatus.Accepted),
                ("Odrzucone", InvoiceStatus.Rejected)
            ];
            var pages = await Task.WhenAll(statuses.Select(s =>
                Api.GetAsync<PagedResult<InvoiceListItemDto>>($"api/invoices?status={s.Item2}&pageSize=1")));
            for (var n = 0; n < statuses.Length; n++)
                counters.Add((statuses[n].Item1, statuses[n].Item2, pages[n].Value?.TotalCount ?? 0));

            var paymentsTask = Api.GetAsync<PaymentsSummaryDto>("api/payments/summary");
            var dashboardTask = Api.GetAsync<DashboardDto>("api/dashboard");
            var syncTask = Api.GetAsync<ReceivedSyncStatusDto>("api/received-invoices/sync-status");
            payments = (await paymentsTask).Value;
            dashboard = (await dashboardTask).Value;
            sync = (await syncTask).Value;

            if (dashboard is { Months.Count: > 0 } d)
            {
                current = d.Months[^1];
                previous = d.Months.Count > 1 ? d.Months[^2] : null;
                salesTrend = d.Months.TakeLast(7).Select(m => m.SalesNet).ToList();
                costsTrend = d.Months.TakeLast(7).Select(m => m.CostsNet).ToList();
            }
            BuildTodos();
        }

        loading = false;
    }

    protected void BuildTodos()
    {
        int Count(InvoiceStatus s) => counters.FirstOrDefault(c => c.status == s).count;
        var drafts = Count(InvoiceStatus.Draft);
        var rejected = Count(InvoiceStatus.Rejected);

        if (!company!.HasKsefToken && Ctx.IsOwner)
            todos.Add(new("key", "icon-warning", Icons.Material.Outlined.Key, Color.Warning, "Połącz firmę z KSeF", "Bez tokenu KSeF nie wyślesz faktur ani nie pobierzesz faktur kosztowych.", "Skonfiguruj", "firma", true));
        if (drafts > 0 && Ctx.CanIssue)
            todos.Add(new("send", "icon-primary", Icons.Material.Outlined.Send, Color.Primary, $"{drafts} {Szkic(drafts)} do wysłania do KSeF", "Sprawdź szkice i wyślij je jednym kliknięciem.", "Przejrzyj", "faktury?status=Draft", true));
        if (rejected > 0 && Ctx.CanIssue)
            todos.Add(new("alert", "icon-danger", Icons.Material.Outlined.ErrorOutline, Color.Error, $"{rejected} {Faktur(rejected)} {(rejected == 1 ? "odrzucona" : "odrzucone")} przez KSeF", "Popraw dane wskazane w komunikacie KSeF i wyślij ponownie.", "Popraw", "faktury?status=Rejected"));
        if (payments is { ReceivablesOverdueCount: > 0 } p)
            todos.Add(new("clock", "icon-danger", Icons.Material.Outlined.Schedule, Color.Error, $"{p.ReceivablesOverdueCount} {Faktur(p.ReceivablesOverdueCount)} po terminie", $"Nabywcy zalegają z {Format.Money(p.ReceivablesOverdue)} - wyślij przypomnienie.", "Zobacz", "faktury?payment=Overdue"));
        if (payments is { PayablesOverdueCount: > 0 } q)
            todos.Add(new("wallet", "icon-warning", Icons.Material.Outlined.AccountBalanceWallet, Color.Warning, $"Faktury kosztowe po terminie: {q.PayablesOverdueCount}", $"Do zapłaty dostawcom {Format.Money(q.PayablesOverdue)}.", "Zobacz", "faktury-otrzymane?payment=Overdue"));
    }

    protected static string MonthName(MonthlyTotalsDto m) => Pl.DateTimeFormat.GetMonthName(m.Month);

    /// <summary>Polska odmiana: 1 faktura, 2-4 faktury, 5+ faktur (12-14 faktur).</summary>
    protected static string Faktur(int n) =>
        n == 1 ? "faktura" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "faktury" : "faktur";

    protected static string Szkic(int n) =>
        n == 1 ? "szkic" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "szkice" : "szkiców";

    protected static string Spraw(int n) =>
        n == 1 ? "sprawa" : n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14 ? "sprawy" : "spraw";
}
