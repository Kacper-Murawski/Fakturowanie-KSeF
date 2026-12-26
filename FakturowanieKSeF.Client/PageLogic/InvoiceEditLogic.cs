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
/// Logika strony „InvoiceEdit” wspólna dla obu szat graficznych (D61): ładowanie i zapis danych, walidacja, wywołania API.
/// Widoki <c>Skins/Ksiegowa/InvoiceEdit.razor</c> i <c>Skins/Klasyczna/InvoiceEdit.razor</c> dziedziczą po tej klasie i różnią się tylko wyglądem.
/// </summary>
public abstract class InvoiceEditLogic : ComponentBase
{
    [Inject] protected ApiClient Api { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;

    [Parameter] public int? Id { get; set; }

    /// <summary>Faktura-wzór dla „Wystaw podobną” (adres /faktury/nowa?wzor=5).</summary>
    [SupplyParameterFromQuery(Name = "wzor")] public int? TemplateId { get; set; }

    /// <summary>Faktura korygowana dla nowej faktury korygującej (adres /faktury/nowa?korekta=5).</summary>
    [SupplyParameterFromQuery(Name = "korekta")] public int? CorrectedId { get; set; }

    /// <summary>Nowa faktura proforma (adres /faktury/nowa?proforma=true) - D42.</summary>
    [SupplyParameterFromQuery(Name = "proforma")] public bool? Proforma { get; set; }

    protected InvoiceDto? corrected;
    protected IReadOnlyList<InvoiceItemDto> before = [];
    protected CorrectionTotals? correctionTotals;
    protected bool IsCorrection => model?.CorrectedInvoiceId is not null;

    protected string Title => (Id, IsCorrection, model?.IsProforma == true) switch
    {
        (null, true, _) => "Nowa faktura korygująca",
        (null, false, true) => "Nowa faktura proforma",
        (null, false, false) => "Nowa faktura",
        (_, true, _) => $"Edycja korekty {originalNumber}",
        (_, _, true) => $"Edycja proformy {originalNumber}",
        _ => $"Edycja faktury {originalNumber}"
    };

    protected SaveInvoiceRequest? model;
    protected List<CustomerDto> customers = [];
    protected List<ProductDto> products = [];
    protected InvoiceTotals totals = InvoiceCalculator.Calculate([]);
    protected DeepValidator? validator;
    protected ApiProblem? problem;
    protected string? suggestedNumber, originalNumber, companyAccount, templateNumber;
    protected bool busy, companyMissing;

    protected CustomerDto? SelectedCustomer => customers.FirstOrDefault(c => c.Id == model?.CustomerId);

    protected override async Task OnParametersSetAsync()
    {
        var company = await Api.GetAsync<CompanyDto>("api/company");
        if (company.Value is null)
        {
            companyMissing = true;
            return;
        }
        companyAccount = company.Value.BankAccountNumber;
        customers = (await Api.GetAsync<List<CustomerDto>>("api/customers")).Value ?? [];
        products = (await Api.GetAsync<List<ProductDto>>("api/products")).Value ?? [];

        if (Id is null)
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            model = new SaveInvoiceRequest
            {
                IssueDate = today,
                DueDate = today.AddDays(14),
                Buyer = NewBuyer(),
                Items = [new SaveInvoiceItemRequest()],
                IsProforma = Proforma == true
            };
            templateNumber = null; // przejście z „Wystaw podobną” do pustej „Nowej faktury” (ten sam komponent)
            corrected = null;
            if (TemplateId is not null) await CopyFromTemplateAsync(TemplateId.Value, today);
            if (CorrectedId is not null) await StartCorrectionAsync(CorrectedId.Value, today);
            await SuggestNumberAsync();
        }
        else
        {
            var result = await Api.GetAsync<InvoiceDto>($"api/invoices/{Id}");
            problem = result.Problem;
            if (result.Value is not { } i) return;

            if (i.Status is not (InvoiceStatus.Draft or InvoiceStatus.Rejected))
            {
                Navigation.NavigateTo($"faktury/{Id}");
                return;
            }

            originalNumber = i.Number;
            model = new SaveInvoiceRequest
            {
                Number = i.Number, IssueDate = i.IssueDate, IssuePlace = i.IssuePlace, SaleDate = i.SaleDate,
                Currency = i.Currency, PaymentMethod = i.PaymentMethod, DueDate = i.DueDate, PaidOn = i.PaidOn,
                IsProforma = i.Kind == InvoiceKind.Proforma,
                BankAccountNumber = i.BankAccountNumber, CustomerId = i.CustomerId, Version = i.Version,
                ExemptionBasis = i.ExemptionBasis,
                Buyer = i.CustomerId is null
                    ? new SaveInvoiceBuyerRequest
                    {
                        Name = i.Buyer.Name, Nip = i.Buyer.Nip,
                        Address = new AddressDto { Street = i.Buyer.Address.Street, PostalCode = i.Buyer.Address.PostalCode, City = i.Buyer.Address.City, CountryCode = i.Buyer.Address.CountryCode }
                    }
                    : null,
                Items = i.Items.Select(x => new SaveInvoiceItemRequest
                {
                    Name = x.Name, Unit = x.Unit, Quantity = Trim(x.Quantity), UnitNetPrice = Trim(x.UnitNetPrice), VatRate = x.VatRate
                }).ToList()
            };

            if (i.Correction is { } c)
            {
                model.Buyer = null;
                model.CorrectedInvoiceId = c.CorrectedInvoiceId;
                model.CorrectionReason = c.Reason;
                model.CorrectionType = c.Type;
                before = c.ItemsBefore;
                corrected = (await Api.GetAsync<InvoiceDto>($"api/invoices/{c.CorrectedInvoiceId}")).Value;
            }
        }

        Recalculate();
        await LoadRateAsync();
    }

    protected static SaveInvoiceBuyerRequest NewBuyer() => new();

    /// <summary>Usuwa zbędne zera po przecinku (baza przechowuje ilość z 6 miejscami: 10.000000 → 10).</summary>
    protected static decimal Trim(decimal value) => value / 1.000000000000000000000000000000000m;

    /// <summary>
    /// Nowa faktura korygująca: stan przed korektą to pozycje faktury albo jej ostatniej przyjętej korekty;
    /// formularz zaczyna od tego stanu, a użytkownik wprowadza zmiany (stan po korekcie).
    /// </summary>
    protected async Task StartCorrectionAsync(int correctedId, DateOnly today)
    {
        var result = await Api.GetAsync<InvoiceDto>($"api/invoices/{correctedId}");
        if (result.Value is not { } original)
        {
            problem = result.Problem;
            model = null;
            return;
        }

        corrected = original;
        // Stan przed korektą liczy serwer: po ostatniej korekcie PRZYJĘTEJ przez KSeF, z kwotami zapisanymi (FAK-1, FAK-2)
        var state = await Api.GetAsync<CorrectionStateDto>($"api/invoices/{correctedId}/correction-state");
        if (state.Value is not { } current)
        {
            problem = state.Problem;
            model = null;
            return;
        }
        if (current.NotCorrectable is { } reason)
        {
            problem = new ApiProblem { Status = 409, Title = reason };
            model = null;
            return;
        }
        before = current.Items;

        model!.CorrectedInvoiceId = original.Id;
        model.CorrectionType = CorrectionType.CorrectionDate;
        model.Buyer = null;
        model.CustomerId = null;
        model.PaymentMethod = original.PaymentMethod;
        model.Currency = original.Currency;
        model.BankAccountNumber = original.BankAccountNumber;
        model.ExemptionBasis = original.ExemptionBasis;
        model.DueDate = null;
        if (today < original.IssueDate) model.IssueDate = original.IssueDate;
        model.Items = before.Select(x => new SaveInvoiceItemRequest
        {
            Name = x.Name, Unit = x.Unit, Quantity = Trim(x.Quantity), UnitNetPrice = Trim(x.UnitNetPrice), VatRate = x.VatRate
        }).ToList();
    }

    /// <summary>
    /// „Wystaw podobną”: nowy szkic z nabywcą, pozycjami i warunkami płatności faktury-wzoru. Numer jest nadawany
    /// od nowa, data wystawienia to dzisiaj, a termin płatności zachowuje odstęp dni z wzoru.
    /// </summary>
    protected async Task CopyFromTemplateAsync(int templateId, DateOnly today)
    {
        var result = await Api.GetAsync<InvoiceDto>($"api/invoices/{templateId}");
        if (result.Value is not { } t)
        {
            problem = result.Problem;
            return;
        }

        templateNumber = t.Number;
        model!.IssuePlace = t.IssuePlace;
        model.PaymentMethod = t.PaymentMethod;
        model.Currency = t.Currency;
        model.DueDate = t.DueDate is { } due ? today.AddDays(due.DayNumber - t.IssueDate.DayNumber) : null;
        model.BankAccountNumber = t.BankAccountNumber;
        model.ExemptionBasis = t.ExemptionBasis;

        // Kontrahent z książki adresowej (aktualne dane), a gdy został usunięty - kopia danych nabywcy z wzoru
        if (t.CustomerId is { } customerId && customers.Any(c => c.Id == customerId))
        {
            model.CustomerId = customerId;
            model.Buyer = null;
        }
        else
        {
            model.Buyer = new SaveInvoiceBuyerRequest
            {
                Name = t.Buyer.Name, Nip = t.Buyer.Nip,
                Address = new AddressDto { Street = t.Buyer.Address.Street, PostalCode = t.Buyer.Address.PostalCode, City = t.Buyer.Address.City, CountryCode = t.Buyer.Address.CountryCode }
            };
        }

        model.Items = t.Items.Select(x => new SaveInvoiceItemRequest
        {
            Name = x.Name, Unit = x.Unit, Quantity = Trim(x.Quantity), UnitNetPrice = Trim(x.UnitNetPrice), VatRate = x.VatRate
        }).ToList();
    }

    protected async Task SuggestNumberAsync()
    {
        if (Id is not null || model is null) return;
        var kind = IsCorrection ? InvoiceKind.Correction : model.IsProforma ? InvoiceKind.Proforma : InvoiceKind.Vat;
        var result = await Api.GetAsync<NextNumber>($"api/invoices/next-number?issueDate={model.IssueDate:yyyy-MM-dd}&kind={kind}");
        suggestedNumber = result.Value?.Number;
    }

    protected void OnCustomerChanged(int? id)
    {
        model!.CustomerId = id;
        model.Buyer = model.CustomerId is null ? NewBuyer() : null;
    }

    protected string CustomerLabel(int? id) =>
        customers.FirstOrDefault(c => c.Id == id) is { } c
            ? $"{c.Name}{(c.Nip is null ? "" : $" (NIP {Format.Nip(c.Nip)})")}"
            : "— wpisz dane nabywcy ręcznie —";

    protected async Task OnIssueDateChanged(DateOnly? value)
    {
        if (value is not { } d) return;
        model!.IssueDate = d;
        await OnDatesChangedAsync();
    }

    protected async Task OnSaleDateChanged(DateOnly? value)
    {
        model!.SaleDate = value;
        await LoadRateAsync();
    }

    protected async Task OnCurrencyChanged(string value)
    {
        model!.Currency = value;
        await LoadRateAsync();
    }

    protected void FillBuyerFromRegistry(VatRegistryEntryDto entry)
    {
        model!.Buyer!.Name = entry.Name;
        VatRegistryLookup.CopyAddress(entry, model.Buyer.Address);
    }

    protected void AddItem()
    {
        model!.Items.Add(new SaveInvoiceItemRequest { VatRate = model.Items.LastOrDefault()?.VatRate ?? VatRate.Rate23 });
        Recalculate();
    }

    protected void RemoveItem(int index)
    {
        model!.Items.RemoveAt(index);
        Recalculate();
    }

    protected ExchangeRateDto? rate;
    protected string? rateError;

    protected async Task OnDatesChangedAsync()
    {
        await SuggestNumberAsync();
        await LoadRateAsync();
    }

    /// <summary>Podgląd kursu NBP dla waluty obcej (D43) - dzień sprzedaży albo wystawienia.</summary>
    protected async Task LoadRateAsync()
    {
        rate = null;
        rateError = null;
        if (model is null || !Currencies.IsForeign(model.Currency)) return;
        var taxPoint = model.SaleDate ?? model.IssueDate;
        var result = await Api.GetAsync<ExchangeRateDto>($"api/exchange-rates/{model.Currency}?date={taxPoint:yyyy-MM-dd}");
        rate = result.Value;
        // Błąd walidacji (np. data spoza zakresu kursów NBP) - konkretny komunikat zamiast ogólnego tytułu
        rateError = result.Problem?.Errors.Values.SelectMany(e => e).FirstOrDefault() ?? result.Problem?.Title;
    }

    protected void Recalculate()
    {
        if (model is null) return;
        var after = model!.Items.Select(i => new LineInput(i.Quantity, i.UnitNetPrice, i.VatRate)).ToList();
        totals = InvoiceCalculator.Calculate(after);
        correctionTotals = IsCorrection
            ? InvoiceCalculator.CalculateCorrection(InvoiceCalculator.FromStored(
                before.Select(b => new InvoiceCalculator.StoredLine(b.VatRate, b.NetAmount, b.VatAmount, b.GrossAmount))), after)
            : null;
    }

    protected async Task SaveAsync()
    {
        busy = true;
        var result = Id is null
            ? await Api.PostAsync<InvoiceDto>("api/invoices", model!)
            : await Api.PutAsync<InvoiceDto>($"api/invoices/{Id}", model!);
        busy = false;

        problem = result.Problem;
        if (result.Value is { } saved) Navigation.NavigateTo($"faktury/{saved.Id}");
        else if (problem is not null) validator?.ShowServerErrors(problem);
    }

    protected sealed record NextNumber(string Number);

    /// <summary>Zapłata przy wystawieniu (np. gotówka): domyślnie w dniu wystawienia, bez terminu płatności.</summary>
    protected void TogglePaid(bool paid)
    {
        model!.PaidOn = paid ? model.IssueDate : null;
        if (paid) model.DueDate = null;
    }

    // ---------------- katalog towarów i usług (D35) ----------------

    protected ProductDto? FindProduct(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : products.FirstOrDefault(p => string.Equals(p.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Wybranie nazwy z katalogu (podpowiedź lub pełna nazwa) uzupełnia jednostkę, cenę i stawkę VAT.</summary>
    protected void FillFromCatalog(SaveInvoiceItemRequest item)
    {
        if (FindProduct(item.Name) is not { } p) return;
        item.Name = p.Name;
        item.Unit = p.Unit;
        item.UnitNetPrice = p.UnitNetPrice;
        item.VatRate = p.VatRate;
        Recalculate();
    }

    protected async Task AddToCatalogAsync(SaveInvoiceItemRequest item)
    {
        var result = await Api.PostAsync<ProductDto>("api/products", new SaveProductRequest
        {
            Name = item.Name.Trim(), Unit = item.Unit, UnitNetPrice = item.UnitNetPrice, VatRate = item.VatRate
        });
        if (result.Value is { } added) products = [.. products, added];
        else problem = result.Problem;
    }

    protected async Task SetProformaAsync(bool proforma)
    {
        model!.IsProforma = proforma;
        if (proforma) model.PaidOn = null;
        await SuggestNumberAsync();
    }

    // Szata klasyczna: wybór nabywcy z natywnej listy <select>
    protected void OnCustomerSelected(ChangeEventArgs e) =>
        OnCustomerChanged(int.TryParse(e.Value?.ToString(), out var id) ? id : null);
}
