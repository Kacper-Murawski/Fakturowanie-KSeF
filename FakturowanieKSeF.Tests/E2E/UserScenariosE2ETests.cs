using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.RegularExpressions;
using FakturowanieKSeF.Contracts;
using FakturowanieKSeF.Ksef;
using FakturowanieKSeF.Tests.Infrastructure;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace FakturowanieKSeF.Tests.E2E;

/// <summary>
/// Testy E2E głównych scenariuszy użytkownika w prawdziwej przeglądarce (Chromium, ustawienia pl-PL):
/// cały stos - interfejs Blazor, API, baza PostgreSQL, usługi w tle; KSeF zastąpiony atrapą.
/// </summary>
[Collection("E2E")]
public class UserScenariosE2ETests(E2EFixture fx)
{
    // ------------------------------------------------------------------ kroki wielokrotnego użytku

    /// <summary>
    /// Rejestracja z potwierdzeniem adresu (D53): formularz → „sprawdź skrzynkę” → link z wiadomości → logowanie →
    /// strona danych firmy.
    /// </summary>
    private async Task RegisterAsync(IPage page, string? email = null)
    {
        email ??= $"e2e_{Guid.NewGuid():N}@example.com";
        await page.GotoAsync("/register");
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", "Haslo123!");
        await page.FillAsync("#password2", "Haslo123!");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator("[data-testid=check-mailbox]")).ToContainTextAsync(email);

        await page.GotoAsync(await MailLinkAsync(email, "Potwierdź adres e-mail", "/potwierdz-email#"));
        await Expect(page.Locator("[data-testid=email-confirmed]")).ToBeVisibleAsync();

        await LoginAsync(page, email);
        await page.GotoAsync("/firma");
        await Expect(page.Locator("h1")).ToBeVisibleAsync();
    }

    private static async Task LoginAsync(IPage page, string email, string password = "Haslo123!")
    {
        await page.GotoAsync("/login");
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", password);
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Pulpit");
    }

    /// <summary>Link (ścieżka z fragmentem) z wiadomości o danym temacie - czeka na usługę wysyłki w tle.</summary>
    private async Task<string> MailLinkAsync(string to, string subject, string marker)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        FakturowanieKSeF.Api.Services.Email.OutgoingEmail? mail = null;
        while ((mail = fx.App.Email.To(to).LastOrDefault(m => m.Subject.Contains(subject))) is null && DateTime.UtcNow < deadline)
            await Task.Delay(250);
        Assert.NotNull(mail);
        var start = mail.Body.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, mail.Body);
        return mail.Body[start..].Split('\n')[0].Trim();
    }

    private static async Task CreateCompanyAsync(IPage page, string nip)
    {
        await page.FillAsync("#name", "Pracownia Testowa E2E");
        await page.FillAsync("#nip", nip);
        await page.FillAsync("#company-street", "ul. Testowa 1");
        await page.FillAsync("#company-postal", "00-001");
        await page.FillAsync("#company-city", "Warszawa");
        await page.FillAsync("#bank", "61 1090 1014 0000 0712 1981 2874");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator(".alert-success")).ToContainTextAsync("Zapisano dane firmy");
    }

    private async Task<string> NewUserWithCompanyAsync(IPage page)
    {
        var nip = TestUsers.RandomNip();
        await RegisterAsync(page);
        await CreateCompanyAsync(page, nip);
        return nip;
    }

    private static ILocator Row(IPage page, int index) => page.Locator(".items-table tbody tr").Nth(index);

    private static async Task FillItemAsync(IPage page, int index, string name, string qty, string price, string? vatRate = null)
    {
        var row = Row(page, index);
        await row.Locator("input[aria-label^='Nazwa pozycji']").FillAsync(name);
        await row.Locator("input[aria-label='Ilość']").FillAsync(qty);
        await row.Locator("input[aria-label='Cena netto']").FillAsync(price);
        if (vatRate is not null) await SelectAsync(page, row.Locator(".sel-vat"), Enum.Parse<VatRate>(vatRate).ToDisplayName());
        await row.Locator("input[aria-label='Cena netto']").PressAsync("Tab");
    }

    /// <summary>
    /// Wybór opcji z listy rozwijanej MudBlazor (D60) - to nie jest natywny &lt;select&gt;: kliknięcie pola otwiera
    /// listę w warstwie nad stroną, a opcję wybiera się kliknięciem jej tekstu.
    /// </summary>
    private static async Task SelectAsync(IPage page, ILocator select, string optionText)
    {
        await select.First.ClickAsync();
        var option = page.Locator(".mud-popover-open .mud-list-item")
            .Filter(new() { HasTextRegex = new Regex($"^\\s*{Regex.Escape(optionText)}\\s*$") });
        await option.First.ClickAsync();
        await Expect(page.Locator(".mud-popover-open .mud-list-item")).ToHaveCountAsync(0);
    }

    /// <summary>Pole daty MudBlazor: wpisanie w formacie polskim i zatwierdzenie (Enter), jak użytkownik z klawiatury.</summary>
    private static async Task FillDateAsync(IPage page, string selector, DateOnly date)
    {
        await page.FillAsync(selector, date.ToString("dd.MM.yyyy"));
        await page.PressAsync(selector, "Tab");
        await Expect(page.Locator(selector)).ToHaveValueAsync(date.ToString("dd.MM.yyyy"));
    }

    private static async Task FillManualBuyerAsync(IPage page, string name, string? nip = null)
    {
        await page.FillAsync("#buyer-name", name);
        if (nip is not null) await page.FillAsync("#buyer-nip", nip);
        await page.FillAsync("#buyer-street", "ul. Leśna 3");
        await page.FillAsync("#buyer-postal", "80-001");
        await page.FillAsync("#buyer-city", "Gdańsk");
    }

    // ------------------------------------------------------------------ scenariusze

    [E2EFact]
    public async Task NiezalogowanyUzytkownik_JestPrzekierowanyNaLogowanie_IWracaPoZalogowaniu()
    {
        var page = await fx.NewPageAsync();
        await page.GotoAsync("/faktury");
        await page.WaitForURLAsync(new Regex("/login\\?returnUrl=faktury"));

        // Rejestracja ze słabym hasłem - polskie komunikaty
        await page.GotoAsync("/register");
        await page.FillAsync("#email", $"e2e_{Guid.NewGuid():N}@example.com");
        await page.FillAsync("#password", "haslohaslo");
        await page.FillAsync("#password2", "haslohaslo");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator(".alert-danger")).ToContainTextAsync("Hasło musi zawierać cyfrę");
    }

    [E2EFact]
    public async Task GlownyScenariusz_Firma_Kontrahent_Faktura_Edycja_Lista_Wylogowanie()
    {
        var page = await fx.NewPageAsync();
        await RegisterAsync(page);

        // Walidacja w przeglądarce (NIP z sumą kontrolną, format kodu pocztowego)
        await page.FillAsync("#name", "Pracownia Testowa E2E");
        await page.FillAsync("#nip", "1234567890");
        await page.FillAsync("#company-street", "ul. Testowa 1");
        await page.FillAsync("#company-city", "Warszawa");
        await page.FillAsync("#company-postal", "00001");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.GetByText("Nieprawidłowy numer NIP.")).ToBeVisibleAsync();
        await Expect(page.GetByText("Polski kod pocztowy ma format 00-000.")).ToBeVisibleAsync();
        await CreateCompanyAsync(page, TestUsers.RandomNip());

        // Kontrahent
        await page.GotoAsync("/kontrahenci/nowy");
        await page.FillAsync("#name", "Kontrahent E2E S.A.");
        await page.FillAsync("#nip", "1234563218");
        await page.FillAsync("#customer-street", "ul. Polna 5");
        await page.FillAsync("#customer-postal", "30-001");
        await page.FillAsync("#customer-city", "Kraków");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/kontrahenci$"));
        await Expect(page.Locator("tbody")).ToContainTextAsync("Kontrahent E2E S.A.");

        // Faktura z sumami liczonymi na żywo
        await page.GotoAsync("/faktury/nowa");
        await SelectAsync(page, page.Locator(".sel-customer"), "Kontrahent E2E S.A. (NIP 123-456-32-18)");
        await FillItemAsync(page, 0, "Usługa programistyczna", "10", "150");
        await page.ClickAsync("text=+ Dodaj pozycję");
        await FillItemAsync(page, 1, "Książka", "1", "50", "Rate5");
        await Expect(page.Locator("[data-testid=total-gross]")).ToContainTextAsync("1 897,50");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.Locator("h1")).ToContainTextAsync("FV/");
        await Expect(page.Locator(".fs-5.text-end")).ToContainTextAsync("1 897,50 PLN");

        // Edycja: usunięcie pozycji
        await page.ClickAsync("text=Edytuj");
        await Row(page, 1).Locator("button[title='Usuń pozycję']").ClickAsync();
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.Locator(".fs-5.text-end")).ToContainTextAsync("1 845,00 PLN");

        // Lista i wyszukiwanie (filtr w adresie strony)
        await page.GotoAsync("/faktury");
        await Expect(page.Locator("tbody tr")).ToHaveCountAsync(1);
        await page.FillAsync("#q", "nie-ma-takiej");
        await page.WaitForURLAsync(new Regex("q=nie-ma-takiej"));
        await Expect(page.GetByText("Brak faktur spełniających kryteria.")).ToBeVisibleAsync();

        // Wylogowanie - strony chronione niedostępne
        await page.ClickAsync("text=Wyloguj");
        await page.WaitForURLAsync(new Regex("/login"));
        await page.GotoAsync("/faktury");
        await page.WaitForURLAsync(new Regex("/login"));
    }

    /// <summary>
    /// Regresja D20 (walidacja ilości w kulturze pl-PL) i D22 (poprawienie pola i natychmiastowy zapis):
    /// oba błędy były niewidoczne w testach API.
    /// </summary>
    [E2EFact]
    public async Task Regresja_WalidacjaWKulturzePl_IZapisPoPoprawieniuPola()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);

        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Jan Kowalski");
        await FillItemAsync(page, 0, "Zabieg", "0", "200", "Exempt");

        await page.ClickAsync("button[type=submit]");
        await Expect(page.GetByText("Ilość musi być większa od zera.").First).ToBeVisibleAsync();
        await Expect(page.GetByText("Podaj podstawę prawną zwolnienia z VAT").First).ToBeVisibleAsync();

        // Poprawienie pól i od razu „Zapisz” (bez opuszczania pola) - zapis musi się wykonać
        await Row(page, 0).Locator("input[aria-label='Ilość']").FillAsync("1,5"); // pole liczbowe MudBlazor w kulturze pl-PL - przecinek dziesiętny
        await page.FillAsync("#exemption", "art. 43 ust. 1 pkt 19 ustawy o VAT");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.GetByText("Podstawa zwolnienia z VAT:")).ToBeVisibleAsync();
    }

    [E2EFact]
    public async Task WysylkaDoKsef_BezStatusuKoncowego_WymagaWyjasnienia_ISprawdzPonownie()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Kontrahent Wyjaśnienie S.A.", "1234563218");
        await FillItemAsync(page, 0, "Usługa", "1", "100");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        var id = int.Parse(page.Url.Split('/').Last());

        fx.App.Ksef.ProcessingForever = true; // KSeF przyjął fakturę, ale nie kończy przetwarzania
        try
        {
            await page.ClickAsync("text=Wyślij do KSeF");
            using (var scope = fx.App.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<FakturowanieKSeF.Api.Data.AppDbContext>();
                // Czekamy na wysłanie (numer referencyjny), potem „cofamy” wysyłkę o 25 godzin
                for (var i = 0; i < 60 && !await db.KsefSubmissions.AnyAsync(s => s.InvoiceId == id && s.InvoiceReferenceNumber != null); i++)
                    await Task.Delay(500);
                await db.KsefSubmissions.Where(s => s.InvoiceId == id).ExecuteUpdateAsync(u => u
                    .SetProperty(s => s.SentAt, DateTime.UtcNow.AddHours(-25))
                    .SetProperty(s => s.NextAttemptAt, DateTime.UtcNow));
            }

            var attention = page.Locator("[data-testid=needs-attention]");
            await Expect(attention).ToContainTextAsync("24 godzin", new() { Timeout = 30_000 });
            await Expect(attention).ToContainTextAsync("nie pozwala wysłać jej ponownie");
            await E2EFixture.ScreenshotAsync(page, "39-wymaga-wyjasnienia");
        }
        finally
        {
            fx.App.Ksef.ProcessingForever = false;
        }

        using (var scope = fx.App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<FakturowanieKSeF.Api.Data.AppDbContext>().KsefSubmissions
                .Where(s => s.InvoiceId == id).ExecuteUpdateAsync(u => u.SetProperty(s => s.LastAttemptAt, (DateTime?)null));
        await page.ClickAsync("text=Sprawdź ponownie w KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 30_000 });
    }

    [E2EFact]
    public async Task WysylkaDoKsef_NumerKsef_Upo_IPdfZKodemQr()
    {
        var page = await fx.NewPageAsync();
        var nip = await NewUserWithCompanyAsync(page);

        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Kontrahent Testowy S.A.", "1234563218");
        await FillItemAsync(page, 0, "Usługa programistyczna", "12", "160");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));

        await page.ClickAsync("text=Wyślij do KSeF");
        // Usługa w tle (atrapa KSeF) przetwarza wysyłkę; strona odświeża status automatycznie
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });
        await Expect(page.GetByText("Pobierz UPO")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        await Expect(page.Locator("[data-testid=ksef-number]")).ToContainTextAsync(nip + "-");

        var upo = await page.RunAndWaitForDownloadAsync(() => page.ClickAsync("text=Pobierz UPO"));
        Assert.StartsWith("UPO_" + nip, upo.SuggestedFilename);

        var pdf = await page.RunAndWaitForDownloadAsync(() => page.ClickAsync("text=Pobierz PDF"));
        var path = await pdf.PathAsync();
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path!)[..4]));

        // Faktura przyjęta jest nienaruszalna
        await Expect(page.GetByText("Edytuj")).Not.ToBeVisibleAsync();

        // Rozliczenie: wpłata częściowa (brutto 2 361,60), potem „Oznacz jako opłaconą”
        var panel = page.Locator("[data-testid=payment-panel]");
        await Expect(panel.Locator("[data-testid=payment-badge]")).ToHaveTextAsync("Nieopłacona");
        await panel.Locator("#paid-amount").FillAsync("1000.50"); // pole liczbowe: wartość w formacie HTML (kropka)
        await panel.Locator("#paid-note").FillAsync("zaliczka");
        await panel.Locator("button:has-text('Zarejestruj')").ClickAsync();
        await Expect(panel.Locator("[data-testid=payment-badge]")).ToHaveTextAsync("Częściowo opłacona");
        await Expect(panel.Locator("[data-testid=remaining]")).ToContainTextAsync("1 361,10");
        await E2EFixture.ScreenshotAsync(page, "17-rozliczenie-faktury");

        // Nadpłata - komunikat przy polu kwoty
        await panel.Locator("#paid-amount").FillAsync("5000");
        await panel.Locator("button:has-text('Zarejestruj')").ClickAsync();
        await Expect(panel.GetByText("Kwota przekracza pozostałą do zapłaty")).ToBeVisibleAsync();

        await panel.Locator("button:has-text('Oznacz jako opłaconą')").ClickAsync();
        await Expect(panel.Locator("[data-testid=payment-badge]")).ToHaveTextAsync("Opłacona");
        await Expect(panel.Locator("tbody tr")).ToHaveCountAsync(2);

        // Lista z filtrem rozliczenia i pulpit (brak należności)
        await page.GotoAsync("/faktury?payment=Paid");
        await Expect(page.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(page.Locator("tbody [data-testid=payment-badge]")).ToHaveTextAsync("Opłacona");
        await page.GotoAsync("/faktury?payment=Unpaid");
        await Expect(page.GetByText("Brak faktur spełniających kryteria.")).ToBeVisibleAsync();
        await page.GotoAsync("/");
        await Expect(page.Locator("[data-testid=receivables]")).ToContainTextAsync("0,00 PLN");
    }

    [E2EFact]
    public async Task FakturyOtrzymane_PobranieZKsef_ListaIPodglad()
    {
        var page = await fx.NewPageAsync();
        var nip = await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        // Inny podatnik wystawił fakturę na nasz NIP (atrapa KSeF)
        var stored = DateTimeOffset.UtcNow.AddMinutes(-5);
        var meta = new KsefInvoiceMetadata($"1234563218-20261030-E2E{nip[..6]}-01", "FV/E2E/10/2026", new DateOnly(2026, 10, 30),
            stored, stored, "1234563218", "Hurtownia Dostawca sp. z o.o.", 115m, 19.25m, 134.25m, "PLN");
        lock (fx.App.Ksef.Received) fx.App.Ksef.Received[nip] = [(meta, ReceivedInvoicesTests.ForeignInvoiceXml("1234563218", nip, "FV/E2E/10/2026", 3))];
        fx.App.Ksef.Hwm = DateTimeOffset.UtcNow;

        await page.ClickAsync("nav a[href='faktury-otrzymane']");
        await page.ClickAsync("button:has-text('Pobierz z KSeF')");
        await Expect(page.Locator(".alert-success")).ToContainTextAsync("Pobrano nowe faktury: 1");
        await Expect(page.Locator("tbody")).ToContainTextAsync("Hurtownia Dostawca sp. z o.o.");

        await page.ClickAsync("tbody tr a");
        await Expect(page.Locator("h1")).ToContainTextAsync("FV/E2E/10/2026");
        await Expect(page.Locator(".invoice-sheet")).ToContainTextAsync("Papier A4");

        // Weryfikacja rachunku sprzedawcy na białej liście (atrapa API MF)
        await page.ClickAsync("text=Sprawdź rachunek na białej liście");
        await Expect(page.Locator("[data-testid=bank-check] .alert-success")).ToContainTextAsync("Rachunek jest na białej liście");
        await Expect(page.Locator("[data-testid=bank-check]")).ToContainTextAsync("identyfikator zapytania MF");
        await E2EFixture.ScreenshotAsync(page, "16-faktura-otrzymana-biala-lista");
    }

    [E2EFact]
    public async Task UzytkownikB_NieWidziFakturyUzytkownikaA_PoAdresieStrony()
    {
        var a = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(a);
        await a.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(a, "Tajny Kontrahent");
        await FillItemAsync(a, 0, "Usługa", "1", "100");
        await a.ClickAsync("button[type=submit]");
        await a.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        var url = a.Url;

        var b = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(b);
        await b.GotoAsync(url);
        await Expect(b.Locator(".alert-danger")).ToContainTextAsync("Nie znaleziono");
        await Expect(b.GetByText("Tajny Kontrahent")).Not.ToBeVisibleAsync();
    }

    [E2EFact]
    public async Task DaneKontrahentaZWykazuVat_UzupelnianePoNip()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);

        // Formularz kontrahenta: przycisk aktywny dopiero przy poprawnym NIP
        await page.GotoAsync("/kontrahenci/nowy");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.GetByText("Podaj miejscowość.")).ToBeVisibleAsync();
        await page.FillAsync("#nip", "1234567890");
        await Expect(page.Locator("[data-testid=vat-lookup]")).ToBeDisabledAsync();

        // Podmiot z wykazu (atrapa API MF): nazwa i adres rozbity na pola, stare komunikaty błędów znikają
        await page.FillAsync("#nip", "123-456-32-18");
        await page.ClickAsync("[data-testid=vat-lookup]");
        await Expect(page.Locator("[data-testid=vat-lookup-status]")).ToContainTextAsync("czynny podatnik VAT");
        await Expect(page.Locator("#name")).ToHaveValueAsync("PRZYKŁADOWA SPÓŁKA Z OGRANICZONĄ ODPOWIEDZIALNOŚCIĄ");
        await Expect(page.Locator("#customer-street")).ToHaveValueAsync("ul. Jana Pawła II 15/3");
        await Expect(page.Locator("#customer-postal")).ToHaveValueAsync("61-139");
        await Expect(page.Locator("#customer-city")).ToHaveValueAsync("Poznań");
        await Expect(page.GetByText("Podaj miejscowość.")).Not.ToBeVisibleAsync();
        await E2EFixture.ScreenshotAsync(page, "15-kontrahent-z-wykazu-vat");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/kontrahenci$"));
        await Expect(page.Locator("tbody")).ToContainTextAsync("PRZYKŁADOWA SPÓŁKA");

        // NIP spoza wykazu - komunikat, dane wpisywane ręcznie
        await page.GotoAsync("/faktury/nowa");
        await page.FillAsync("#buyer-nip", TestUsers.RandomNip());
        await page.ClickAsync("[data-testid=vat-lookup]");
        await Expect(page.Locator("[data-testid=vat-lookup-status]")).ToContainTextAsync("nie ma w wykazie podatników VAT");
        await Expect(page.Locator("#buyer-name")).ToHaveValueAsync("");
    }

    [E2EFact]
    public async Task WystawPodobna_KopiujeNabywcePozycjeIWarunki_ZNowymNumerem()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);

        // Faktura-wzór: nabywca wpisany ręcznie, dwie pozycje (w tym zwolniona), termin 7 dni
        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Stały Klient sp. z o.o.", "1234563218");
        await FillItemAsync(page, 0, "Abonament serwisowy", "1", "500");
        await page.ClickAsync("text=+ Dodaj pozycję");
        await FillItemAsync(page, 1, "Szkolenie", "2", "300", "Exempt");
        await page.FillAsync("#exemption", "art. 43 ust. 1 pkt 29 ustawy o VAT");
        await page.ClickAsync("button:has-text('7 dni')");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        var templateUrl = page.Url;
        var templateNumber = await page.Locator("h1").InnerTextAsync();

        await page.ClickAsync("text=Wystaw podobną");
        await page.WaitForURLAsync(new Regex("/faktury/nowa\\?wzor=\\d+$"));
        await Expect(page.Locator("[data-testid=template-info]")).ToContainTextAsync(templateNumber.Replace("Faktura VAT ", ""));
        await Expect(page.Locator("#buyer-name")).ToHaveValueAsync("Stały Klient sp. z o.o.");
        await Expect(page.Locator("#buyer-nip")).ToHaveValueAsync("1234563218");
        await Expect(page.Locator(".items-table tbody tr")).ToHaveCountAsync(2);
        await Expect(Row(page, 1).Locator("input[aria-label^='Nazwa pozycji']")).ToHaveValueAsync("Szkolenie");
        await Expect(page.Locator("#exemption")).ToHaveValueAsync("art. 43 ust. 1 pkt 29 ustawy o VAT");
        await Expect(page.Locator("[data-testid=total-gross]")).ToContainTextAsync("1 215,00");
        await Expect(page.Locator("#number")).ToHaveValueAsync(""); // numer nadany automatycznie przy zapisie

        // Termin zachowuje odstęp 7 dni od daty wystawienia
        var issue = DateOnly.ParseExact(await page.Locator("#issue").InputValueAsync(), "dd.MM.yyyy");
        var due = DateOnly.ParseExact(await page.Locator("#due").InputValueAsync(), "dd.MM.yyyy");
        Assert.Equal(7, due.DayNumber - issue.DayNumber);
        await E2EFixture.ScreenshotAsync(page, "18-wystaw-podobna");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        Assert.NotEqual(templateUrl, page.Url);
        await Expect(page.Locator("h1")).Not.ToHaveTextAsync(templateNumber);
        await Expect(page.Locator(".fs-5.text-end")).ToContainTextAsync("1 215,00 PLN");

        // Zwykła „Nowa faktura” po „Wystaw podobną” jest pusta
        await page.ClickAsync("text=Wystaw podobną");
        await Expect(page.Locator("[data-testid=template-info]")).ToBeVisibleAsync();
        await page.ClickAsync("nav >> text=Nowa faktura");
        await Expect(page.Locator("[data-testid=template-info]")).Not.ToBeVisibleAsync();
        await Expect(page.Locator("#buyer-name")).ToHaveValueAsync("");
    }

    [E2EFact]
    public async Task FakturaKorygujaca_ObnizkaCeny_WysylkaDoKsef_INaleznoscPoKorekcie()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        // Faktura pierwotna: 10 × 100 zł + 23% = 1 230,00 zł, przyjęta w KSeF
        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Odbiorca Korekty sp. z o.o.", "1234563218");
        await FillItemAsync(page, 0, "Usługa wdrożeniowa", "10", "100");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        var originalUrl = page.Url;
        await page.ClickAsync("text=Wyślij do KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });

        // Korekta: obniżka ceny do 80 zł - stan przed korektą i różnica liczona na żywo
        await page.ClickAsync("text=Wystaw korektę");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Nowa faktura korygująca");
        await Expect(page.Locator("[data-testid=correction-header]")).ToContainTextAsync("Odbiorca Korekty sp. z o.o.");
        await Expect(page.Locator("[data-testid=items-before] tbody tr")).ToHaveCountAsync(1);
        await page.FillAsync("#reason", "Rabat za opóźnienie wdrożenia");
        await Row(page, 0).Locator("input[aria-label='Cena netto']").FillAsync("80");
        await Row(page, 0).Locator("input[aria-label='Cena netto']").PressAsync("Tab");
        await Expect(page.Locator("[data-testid=correction-difference]")).ToContainTextAsync("-246,00");
        await E2EFixture.ScreenshotAsync(page, "19-korekta-formularz");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.Locator("h1")).ToContainTextAsync("Faktura korygująca KOR/1/");
        await Expect(page.Locator("[data-testid=correction-info]")).ToContainTextAsync("Rabat za opóźnienie wdrożenia");
        await Expect(page.Locator("[data-testid=correction-total]")).ToContainTextAsync("Do zwrotu: 246,00 PLN");

        await page.ClickAsync("text=Wyślij do KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });
        await E2EFixture.ScreenshotAsync(page, "20-korekta-przyjeta");

        // Faktura pierwotna: lista korekt i należność po korekcie (1 230,00 - 246,00)
        await page.GotoAsync(originalUrl);
        await Expect(page.Locator("[data-testid=corrections]")).ToContainTextAsync("KOR/1/");
        await Expect(page.Locator("[data-testid=payment-panel] [data-testid=remaining]")).ToContainTextAsync("984,00");

        await page.GotoAsync("/faktury");
        await Expect(page.Locator("tbody .ks-tag:has-text('KOR')")).ToHaveCountAsync(1);
    }

    [E2EFact]
    public async Task ZaplaconoPrzyWystawieniu_TrafiaDoKsef_IFakturaJestOplacona()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        // Sprzedaż za gotówkę: zapłacono w dniu wystawienia, bez terminu płatności
        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Klient Gotówkowy", "1234563218");
        await FillItemAsync(page, 0, "Naprawa sprzętu", "1", "200");
        await SelectAsync(page, page.Locator(".sel-payment"), "Gotówka");
        await page.CheckAsync("#paid");
        await Expect(page.Locator("#due")).ToHaveCountAsync(0); // termin zbędny - faktura zapłacona
        await Expect(page.Locator("#paid-on")).ToHaveValueAsync(await page.Locator("#issue").InputValueAsync());
        await E2EFixture.ScreenshotAsync(page, "21-zaplacono-przy-wystawieniu");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.Locator("[data-testid=paid-at-issue]")).ToBeVisibleAsync();

        await page.ClickAsync("text=Wyślij do KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });

        // Rozliczenie: zapłata z faktury, bez możliwości usunięcia
        var panel = page.Locator("[data-testid=payment-panel]");
        await Expect(panel).ToContainTextAsync("w fakturze");
        await Expect(panel.Locator("button[title='Usuń płatność']")).ToHaveCountAsync(0);
        await Expect(panel.Locator("text=Zarejestruj")).ToHaveCountAsync(0);
    }

    [E2EFact]
    public async Task EksportDlaKsiegowej_PodsumowanieMiesiaca_IPobraniePaczki()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Klient Miesięczny", "1234563218");
        await FillItemAsync(page, 0, "Abonament", "1", "1000");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await page.ClickAsync("text=Wyślij do KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });
        var issue = DateTime.Today;

        await page.ClickAsync("nav >> text=Eksport dla księgowej");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Eksport dla księgowej");
        await page.FillAsync("#month", issue.ToString("yyyy-MM"));
        await page.Locator("#month").DispatchEventAsync("change");
        await Expect(page.Locator("[data-testid=sales-count]")).ToHaveTextAsync("1 faktura");
        await Expect(page.Locator("[data-testid=export-summary]")).ToContainTextAsync("1 230,00");
        await E2EFixture.ScreenshotAsync(page, "22-eksport-dla-ksiegowej");

        var download = await page.RunAndWaitForDownloadAsync(() => page.ClickAsync("[data-testid=download-package]"));
        Assert.Equal($"ksiegowosc_{issue:yyyy-MM}.zip", download.SuggestedFilename);
        using var zip = new System.IO.Compression.ZipArchive(File.OpenRead(await download.PathAsync()));
        Assert.Contains(zip.Entries, e => e.FullName.StartsWith("sprzedaz/FV_1_") && e.FullName.EndsWith("_UPO.xml"));
    }

    [E2EFact]
    public async Task KatalogProduktow_PodpowiadaPozycjeNaFakturze_IZapisujeNowa()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);

        // Katalog: usługa w cenie 1 234,50 zł netto, 8% (przecinek dziesiętny w polu liczbowym pl-PL)
        await page.ClickAsync("nav >> text=Katalog");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Katalog towarów i usług");
        await page.FillAsync("#product-name", "Przegląd klimatyzacji");
        await page.FillAsync("#product-unit", "usł.");
        await page.FillAsync("#product-price", "1234.50");
        await page.SelectOptionAsync("#product-vat", "Rate8");
        await page.ClickAsync("button:has-text('Dodaj do katalogu')");
        await Expect(page.Locator("[data-testid=products] tbody tr")).ToHaveCountAsync(1);
        await Expect(page.Locator("[data-testid=products]")).ToContainTextAsync("1 333,26"); // brutto
        await E2EFixture.ScreenshotAsync(page, "23-katalog");

        // Faktura: wpisanie nazwy z katalogu uzupełnia jednostkę, cenę i stawkę
        await page.ClickAsync("nav >> text=Nowa faktura");
        await FillManualBuyerAsync(page, "Klient Katalogowy", "1234563218");
        var row = Row(page, 0);
        await row.Locator("input[aria-label^='Nazwa pozycji']").FillAsync("przegląd klimatyzacji");
        await Expect(row.Locator("input[aria-label^='Nazwa pozycji']")).ToHaveValueAsync("Przegląd klimatyzacji");
        await Expect(row.Locator("input[aria-label='Jednostka miary']")).ToHaveValueAsync("usł.");
        await Expect(row.Locator("input[aria-label='Cena netto']")).ToHaveValueAsync("1234,5");
        await Expect(row.Locator(".sel-vat input").First).ToHaveValueAsync("8%");
        await Expect(page.Locator("[data-testid=total-gross]")).ToContainTextAsync("1 333,26");

        // Nowa pozycja spoza katalogu - „zapisz w katalogu”
        await page.ClickAsync("text=+ Dodaj pozycję");
        await FillItemAsync(page, 1, "Dojazd do klienta", "1", "50");
        await Row(page, 1).Locator("button:has-text('zapisz w katalogu')").ClickAsync();
        await Expect(Row(page, 1).Locator("button:has-text('zapisz w katalogu')")).ToHaveCountAsync(0);
        await E2EFixture.ScreenshotAsync(page, "24-pozycja-z-katalogu");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await page.ClickAsync("nav >> text=Katalog");
        await Expect(page.Locator("[data-testid=products] tbody tr")).ToHaveCountAsync(2);
    }

    [E2EFact]
    public async Task WysylkaFakturyEmailem_AdresZKontrahenta_IHistoriaWysylek()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        // Kontrahent z adresem e-mail
        var buyerEmail = $"ksiegowosc_{Guid.NewGuid():N}@kontrahent.example";
        await page.GotoAsync("/kontrahenci/nowy");
        await page.FillAsync("#name", "Odbiorca Maili S.A.");
        await page.FillAsync("#nip", "1234563218");
        await page.FillAsync("#email", buyerEmail);
        await page.FillAsync("#customer-street", "ul. Polna 5");
        await page.FillAsync("#customer-postal", "30-001");
        await page.FillAsync("#customer-city", "Kraków");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/kontrahenci$"));

        await page.GotoAsync("/faktury/nowa");
        await SelectAsync(page, page.Locator(".sel-customer"), "Odbiorca Maili S.A. (NIP 123-456-32-18)");
        await FillItemAsync(page, 0, "Usługa", "1", "100");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await page.ClickAsync("text=Wyślij do KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });

        // Formularz podpowiada adres kontrahenta
        var panel = page.Locator("[data-testid=email-panel]");
        await panel.Locator("button:has-text('Wyślij e-mailem')").ClickAsync();
        await Expect(page.Locator("#email-to")).ToHaveValueAsync(buyerEmail);
        await page.FillAsync("#email-message", "Dziękujemy za zamówienie.");
        await E2EFixture.ScreenshotAsync(page, "25-wysylka-email");
        await panel.Locator("button[type=submit]").ClickAsync();

        // Usługa w tle wysyła wiadomość, historia odświeża się sama
        await Expect(panel.Locator("[data-testid=email-history]")).ToContainTextAsync("wysłano", new() { Timeout = 30_000 });
        var mail = Assert.Single(fx.App.Email.To(buyerEmail));
        Assert.Contains("Dziękujemy za zamówienie.", mail.Body);
        Assert.Equal(2, mail.Attachments!.Count);
    }

    [E2EFact]
    public async Task PrzypomnienieOPlatnosci_IUstawieniaAutomatycznychPrzypomnien()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        // Ustawienia na stronie „Moja firma”
        var settings = page.Locator("[data-testid=notification-settings]");
        await settings.Locator("#auto-reminders").CheckAsync();
        await page.FillAsync("#reminder-days", "5");
        await settings.Locator("button:has-text('Zapisz ustawienia')").ClickAsync();
        await Expect(settings.GetByText("Zapisano.")).ToBeVisibleAsync();
        await E2EFixture.ScreenshotAsync(page, "26-ustawienia-powiadomien");

        // Faktura po terminie, wysłana wcześniej e-mailem
        var buyerEmail = $"dluznik_{Guid.NewGuid():N}@kontrahent.example";
        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Dłużnik sp. z o.o.", "1234563218");
        await FillItemAsync(page, 0, "Usługa", "1", "500");
        await FillDateAsync(page, "#issue", new DateOnly(2026, 9, 1));
        await FillDateAsync(page, "#due", new DateOnly(2026, 9, 15));
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await page.ClickAsync("text=Wyślij do KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });

        var panel = page.Locator("[data-testid=email-panel]");
        await panel.Locator("button:has-text('Wyślij e-mailem')").ClickAsync();
        await page.FillAsync("#email-to", buyerEmail);
        await panel.Locator("button[type=submit]").ClickAsync();
        await Expect(panel.Locator("[data-testid=email-history]")).ToContainTextAsync("wysłano", new() { Timeout = 30_000 });

        // Przypomnienie: adres podpowiedziany z poprzedniej wysyłki, kwota pozostała w nagłówku
        await panel.Locator("button:has-text('Przypomnij o płatności')").ClickAsync();
        await Expect(panel).ToContainTextAsync("pozostało 615,00 PLN");
        await Expect(page.Locator("#email-to")).ToHaveValueAsync(buyerEmail);
        await panel.Locator("button[type=submit]").ClickAsync();
        await Expect(panel.Locator("[data-testid=email-history] tbody tr")).ToHaveCountAsync(2);
        await Expect(panel.Locator("[data-testid=email-history] tbody tr").First).ToContainTextAsync("przypomnienie o płatności");
        await Expect(panel.Locator("[data-testid=email-history] tbody tr").First).ToContainTextAsync("wysłano", new() { Timeout = 30_000 });
        // Regresja: znacznik stanu musi mieć tło i czytelny kolor tekstu (plakietka pill-success, D50)
        await Expect(panel.Locator("[data-testid=email-history] .pill").First).ToHaveCSSAsync("background-color", "rgb(231, 246, 236)");
        await Expect(panel.Locator("[data-testid=email-history] .pill").First).ToHaveCSSAsync("color", "rgb(22, 101, 52)");
        await E2EFixture.ScreenshotAsync(page, "27-przypomnienie-o-platnosci");

        var mails = fx.App.Email.To(buyerEmail);
        Assert.Contains(mails, m => m.Subject.StartsWith("Przypomnienie o płatności") && m.Body.Contains("615,00 PLN"));
    }

    [E2EFact]
    public async Task PowiadomienieONowejFakturzeKosztowej_PoPobraniuZKsef()
    {
        var page = await fx.NewPageAsync();
        var nip = await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        var address = $"wlasciciel_{Guid.NewGuid():N}@example.com";
        var settings = page.Locator("[data-testid=notification-settings]");
        await settings.Locator("#notify-received").CheckAsync();
        await page.FillAsync("#notification-email", address);
        await settings.Locator("button:has-text('Zapisz ustawienia')").ClickAsync();
        await Expect(settings.GetByText("Zapisano.")).ToBeVisibleAsync();

        // Sprzedawca wystawił fakturę na nasz NIP (atrapa KSeF)
        var stored = DateTimeOffset.UtcNow.AddMinutes(-5);
        var meta = new KsefInvoiceMetadata($"1234563218-20261105-N{nip[..6]}00000-01", "FV/POW/11/2026", new DateOnly(2026, 11, 5),
            stored, stored, "1234563218", "Hurtownia Dostawca sp. z o.o.", 115m, 19.25m, 134.25m, "PLN");
        lock (fx.App.Ksef.Received) fx.App.Ksef.Received[nip] = [(meta, ReceivedInvoicesTests.ForeignInvoiceXml("1234563218", nip, "FV/POW/11/2026", 3))];
        fx.App.Ksef.Hwm = DateTimeOffset.UtcNow;

        await page.ClickAsync("nav a[href='faktury-otrzymane']");
        await page.ClickAsync("button:has-text('Pobierz z KSeF')");
        await Expect(page.Locator(".alert-success")).ToContainTextAsync("Pobrano nowe faktury: 1");

        // Usługa w tle wysyła powiadomienie (atrapa poczty)
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (fx.App.Email.To(address).Count == 0 && DateTime.UtcNow < deadline) await Task.Delay(250);
        var mail = Assert.Single(fx.App.Email.To(address));
        Assert.Contains("FV/POW/11/2026", mail.Body);
        Assert.Contains("Hurtownia Dostawca sp. z o.o.", mail.Body);
    }

    [E2EFact]
    public async Task FakturaCykliczna_HarmonogramZFaktury_ISzkicPrzygotowanyWTerminie()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);

        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Klient Abonamentowy sp. z o.o.", "1234563218");
        await FillItemAsync(page, 0, "Abonament serwisowy", "1", "300");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        var templateNumber = (await page.Locator("h1").InnerTextAsync()).Replace("Faktura VAT ", "");

        await page.ClickAsync("text=Ustaw jako cykliczną");
        await Expect(page.Locator("[data-testid=recurring-template]")).ToContainTextAsync(templateNumber);
        await page.FillAsync("#recurring-name", "Abonament serwisowy");
        await page.SelectOptionAsync("#interval", "1");
        var today = DateTime.Today;
        await page.FillAsync("#next-date", today.ToString("yyyy-MM-dd"));
        await E2EFixture.ScreenshotAsync(page, "28-faktura-cykliczna");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/cykliczne$"));
        await Expect(page.Locator("[data-testid=recurring-list]")).ToContainTextAsync("Abonament serwisowy");
        await Expect(page.Locator("[data-testid=recurring-list]")).ToContainTextAsync("co miesiąc");

        // Termin nadszedł - przebieg usługi w tle
        using (var scope = fx.App.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<FakturowanieKSeF.Api.Services.RecurringInvoices>().RunAsync();

        await page.ReloadAsync();
        await Expect(page.Locator("[data-testid=recurring-list]")).ToContainTextAsync("łącznie 1");
        await E2EFixture.ScreenshotAsync(page, "29-faktury-cykliczne-lista");
        await page.Locator("[data-testid=recurring-list] td a[href^='faktury/']").ClickAsync();
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Szkic");
        await Expect(page.Locator("h1")).Not.ToContainTextAsync(templateNumber);
        await Expect(page.Locator(".invoice-sheet")).ToContainTextAsync("Abonament serwisowy");
    }

    [E2EFact]
    public async Task PulpitZWykresami_SprzedazNalezności_INajwiekszyNabywcy()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        foreach (var (buyer, price, monthsAgo) in new[] { ("Stały Klient S.A.", "4200", 0), ("Stały Klient S.A.", "3100", 1), ("Nowy Klient sp. z o.o.", "1800", 0) })
        {
            await page.GotoAsync("/faktury/nowa");
            await FillManualBuyerAsync(page, buyer, "1234563218");
            await FillItemAsync(page, 0, "Usługa", "1", price);
            var issue = DateTime.Today.AddMonths(-monthsAgo);
            await FillDateAsync(page, "#issue", DateOnly.FromDateTime(issue));
            await FillDateAsync(page, "#due", DateOnly.FromDateTime(issue.AddDays(14)));
            await page.ClickAsync("button[type=submit]");
            await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
            await page.ClickAsync("text=Wyślij do KSeF");
            await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });
        }

        await page.ClickAsync("nav >> text=Pulpit");
        var chart = page.Locator("[data-testid=monthly-chart]");
        await Expect(chart.Locator("path.viz-bar[d^='M']")).ToHaveCountAsync(2); // dwa miesiące ze sprzedażą
        await Expect(chart.Locator("title").First).ToContainTextAsync("Sprzedaż");
        await Expect(page.Locator("[data-testid=top-customers]")).ToContainTextAsync("Stały Klient S.A.");
        await Expect(page.Locator("[data-testid=top-customers] .viz-barlist-row").First).ToContainTextAsync("7\u00a0300,00");
        await E2EFixture.ScreenshotAsync(page, "30-pulpit-wykresy");

        // Tabela danych wykresu: polskie nazwy miesi\u0119cy (regresja: \u201eLLLL 2026\u201d) i czytelny tekst w trybie ciemnym
        await page.ClickAsync("[data-testid=theme-toggle]");
        await chart.Locator("[data-testid=chart-table-toggle]").ClickAsync();
        var firstMonth = chart.Locator(".viz-table tbody td").First;
        await Expect(firstMonth).ToHaveTextAsync(new Regex(@"^[a-z\u0105\u0107\u0119\u0142\u0144\u00f3\u015b\u017a\u017c]+ \d{4}$"));
        await Expect(firstMonth).ToHaveCSSAsync("color", "rgb(230, 237, 240)");
        await page.ClickAsync("[data-testid=theme-toggle]");

        // Tabela danych (dostępność): wartości osiągalne bez najeżdżania myszą (tabela jest już rozwinięta wyżej)
        await Expect(chart.Locator("table")).ToContainTextAsync("6\u00a0000,00");
    }

    [E2EFact]
    public async Task LogowanieDwuskladnikowe_WlaczenieKodemZAplikacji_ILogowanieZKodem()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        var email = await page.Locator("[data-testid=user-email]").InnerTextAsync();

        await page.ClickAsync(".top-row a[href='konto']");
        var section = page.Locator("[data-testid=two-factor]");
        await section.Locator("button:has-text('Włącz logowanie dwuskładnikowe')").ClickAsync();
        var key = await section.Locator("[data-testid=shared-key]").InnerTextAsync();
        await Expect(section.Locator("img[alt^='Kod QR']")).ToBeVisibleAsync();
        await E2EFixture.ScreenshotAsync(page, "31-logowanie-dwuskladnikowe");

        await page.FillAsync("#setup-code", Totp.Code(key));
        await section.Locator("button:has-text('Potwierdź i włącz')").ClickAsync();
        await Expect(section.Locator("[data-testid=recovery-codes] code")).ToHaveCountAsync(10);
        await section.Locator("button:has-text('Zapisałem kody')").ClickAsync();
        await Expect(section).ToContainTextAsync("włączone");

        // Ponowne logowanie: hasło, potem kod z aplikacji
        await page.ClickAsync("text=Wyloguj");
        await page.WaitForURLAsync(new Regex("/login"));
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", "Haslo123!");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator("#two-factor-code")).ToBeVisibleAsync();
        await page.FillAsync("#two-factor-code", "000000");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator(".alert-danger")).ToContainTextAsync("Nieprawidłowy kod");

        await page.FillAsync("#two-factor-code", Totp.Code(key, DateTimeOffset.UtcNow.AddSeconds(30)));
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Pulpit");

        // Wyłączenie 2FA wymaga hasła i kodu - sama sesja nie wystarczy (D52)
        await page.ClickAsync(".top-row a[href='konto']");
        await page.FillAsync("#confirm-password", "ZleHaslo1!");
        await page.FillAsync("#confirm-code", Totp.Code(key));
        await section.Locator("button:has-text('Wyłącz')").ClickAsync();
        await Expect(page.Locator("#confirm-password + .invalid-feedback")).ToHaveTextAsync("Nieprawidłowe hasło.");
        await Expect(section).ToContainTextAsync("włączone");

        await page.FillAsync("#confirm-password", "Haslo123!");
        await page.FillAsync("#confirm-code", Totp.Code(key, DateTimeOffset.UtcNow.AddSeconds(30)));
        await section.Locator("button:has-text('Wyłącz')").ClickAsync();
        await Expect(section).ToContainTextAsync("wyłączone");
    }

    [E2EFact]
    public async Task Konto_NiepotwierdzonyAdres_ResetHasla_IZmianaAdresuEmail()
    {
        // Logowanie przed potwierdzeniem adresu - komunikat i ponowna wysyłka linku
        var page = await fx.NewPageAsync();
        var email = $"e2e_{Guid.NewGuid():N}@example.com";
        await page.GotoAsync("/register");
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", "Haslo123!");
        await page.FillAsync("#password2", "Haslo123!");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator("[data-testid=check-mailbox]")).ToBeVisibleAsync();
        await E2EFixture.ScreenshotAsync(page, "38-potwierdz-adres");
        await page.GotoAsync("/login");
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", "Haslo123!");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator(".alert-danger")).ToContainTextAsync("potwierdź adres e-mail");
        await page.ClickAsync("button:has-text('Wyślij link ponownie')");
        await Expect(page.Locator(".alert-success")).ToBeVisibleAsync();
        await page.GotoAsync(await MailLinkAsync(email, "Potwierdź adres e-mail", "/potwierdz-email#"));
        await Expect(page.Locator("[data-testid=email-confirmed]")).ToBeVisibleAsync();

        // Nie pamiętam hasła → link z wiadomości → nowe hasło
        await page.GotoAsync("/login");
        await page.ClickAsync("text=Nie pamiętasz hasła?");
        await page.FillAsync("#email", email);
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator("[data-testid=reset-sent]")).ToBeVisibleAsync();
        await page.GotoAsync(await MailLinkAsync(email, "Ustaw nowe hasło", "/reset-hasla#"));
        await page.FillAsync("#password", "NoweHaslo1!");
        await page.FillAsync("#password2", "NoweHaslo1!");
        await page.ClickAsync("button[type=submit]");
        await Expect(page.Locator("[data-testid=password-changed]")).ToBeVisibleAsync();
        await LoginAsync(page, email, "NoweHaslo1!");

        // Zmiana adresu: wymaga hasła, link na nowy adres, logowanie nowym adresem
        var newEmail = $"e2e_nowy_{Guid.NewGuid():N}@example.com";
        await page.GotoAsync("/konto");
        var section = page.Locator("[data-testid=change-email]");
        await page.FillAsync("#new-email", newEmail);
        await page.FillAsync("#email-password", "ZleHaslo1!");
        await section.Locator("button:has-text('Zmień adres')").ClickAsync();
        await Expect(page.Locator("#email-password + .invalid-feedback")).ToHaveTextAsync("Nieprawidłowe hasło.");
        await page.FillAsync("#email-password", "NoweHaslo1!");
        await section.Locator("button:has-text('Zmień adres')").ClickAsync();
        await Expect(page.Locator("[data-testid=email-change-sent]")).ToBeVisibleAsync();
        await page.GotoAsync(await MailLinkAsync(newEmail, "Potwierdź nowy adres", "/potwierdz-email#"));
        await Expect(page.Locator("[data-testid=email-confirmed]")).ToContainTextAsync(newEmail);

        var fresh = await fx.NewPageAsync();
        await LoginAsync(fresh, newEmail, "NoweHaslo1!");
    }

    [E2EFact]
    public async Task Logowanie_ZAdresemPowrotuNaObcaStrone_ZostajeWAplikacji()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        var email = await page.Locator("[data-testid=user-email]").InnerTextAsync();
        await page.ClickAsync("text=Wyloguj");
        await page.WaitForURLAsync(new Regex("/login"));

        // \\example.com przeglądarka rozwiązałaby jako https://example.com (open redirect, SEC-2)
        await page.GotoAsync("/login?returnUrl=%5C%5Cexample.com%2Flogin");
        await page.FillAsync("#email", email);
        await page.FillAsync("#password", "Haslo123!");
        await page.ClickAsync("button[type=submit]");

        await Expect(page.Locator("h1")).ToHaveTextAsync("Pulpit");
        Assert.StartsWith(fx.BaseUrl, page.Url);
    }

    [E2EFact]
    public async Task FakturaProforma_BezKsef_IZamianaNaFaktureVat()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);

        await page.GotoAsync("/faktury/nowa");
        await page.Locator("[data-testid=kind-proforma]").ClickAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Nowa faktura proforma");
        await Expect(page.Locator("#number")).ToHaveAttributeAsync("placeholder", new Regex("^PRO/1/"));
        await Expect(page.Locator("#paid")).ToHaveCountAsync(0); // proforma nie jest oznaczana jako zapłacona
        await FillManualBuyerAsync(page, "Klient Przedpłata sp. z o.o.", "1234563218");
        await FillItemAsync(page, 0, "Szkolenie zamknięte", "1", "4000");
        await E2EFixture.ScreenshotAsync(page, "32-faktura-proforma");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        var proformaUrl = page.Url;

        await Expect(page.Locator("h1")).ToContainTextAsync("Faktura proforma PRO/1/");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("nie trafia do KSeF");
        await Expect(page.Locator("text=Wyślij do KSeF")).ToHaveCountAsync(0);
        await Expect(page.Locator("text=Pobierz XML (FA(3))")).ToHaveCountAsync(0);

        // Po zapłacie: faktura VAT na podstawie proformy (szkic do sprawdzenia)
        await page.ClickAsync("text=Wystaw fakturę VAT");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+/edycja$"));
        await Expect(page.Locator("h1")).ToContainTextAsync("Edycja faktury FV/1/");
        await Expect(page.Locator("#buyer-name")).ToHaveValueAsync("Klient Przedpłata sp. z o.o.");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.Locator("[data-testid=proforma-source]")).ToContainTextAsync("PRO/1/");
        await Expect(page.Locator("text=Wyślij do KSeF")).ToBeVisibleAsync();

        await page.GotoAsync(proformaUrl);
        await Expect(page.Locator("[data-testid=proforma-links]")).ToContainTextAsync("FV/1/");
        await Expect(page.Locator("text=Wystaw fakturę VAT")).ToHaveCountAsync(0);

        await page.ClickAsync("nav >> text=Faktury");
        await Expect(page.Locator("tbody .ks-tag[title^='Faktura proforma']")).ToHaveCountAsync(1);
    }

    [E2EFact]
    public async Task FakturaWEuro_KursNbp_VatWPln_IWysylkaDoKsef()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Foreign Client GmbH", "1234563218");
        await FillItemAsync(page, 0, "Consulting", "10", "100");
        await FillDateAsync(page, "#issue", new DateOnly(2026, 11, 6));
        await FillDateAsync(page, "#due", new DateOnly(2026, 11, 20));
        await SelectAsync(page, page.Locator(".sel-currency"), "EUR");

        // Kurs z dnia roboczego przed dniem sprzedaży (atrapa NBP) i podatek w PLN liczony na żywo
        var rate = page.Locator("[data-testid=exchange-rate]");
        await Expect(rate).ToContainTextAsync("Kurs średni NBP z 05.11.2026");
        await Expect(rate).ToContainTextAsync("4,3916 PLN");
        await Expect(rate).ToContainTextAsync("1\u00a0010,07 PLN"); // 230,00 EUR × 4,3916
        await Expect(page.Locator("[data-testid=total-gross]")).ToContainTextAsync("1\u00a0230,00 EUR");
        await page.EvaluateAsync("document.querySelector('[data-testid=exchange-rate]').scrollIntoView({block: 'center'})");
        await page.WaitForTimeoutAsync(300);
        await E2EFixture.ScreenshotAsync(page, "33-faktura-w-walucie");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.Locator("[data-testid=exchange-rate]")).ToContainTextAsync("Podatek VAT w PLN: 1\u00a0010,07 PLN");
        await Expect(page.Locator("[data-testid=exchange-rate]")).ToContainTextAsync("tabela");

        await page.ClickAsync("text=Wyślij do KSeF");
        await Expect(page.Locator("[data-testid=status-badge]")).ToContainTextAsync("Przyjęta w KSeF", new() { Timeout = 60_000 });
    }

    [E2EFact]
    public async Task ImportFakturSprzedazySpozaAplikacji_ZKsef()
    {
        var page = await fx.NewPageAsync();
        var nip = await NewUserWithCompanyAsync(page);
        await page.ClickAsync("text=Wygeneruj token testowy");
        await Expect(page.GetByText("Wygenerowano token w testowym KSeF.")).ToBeVisibleAsync();

        // Faktura wystawiona przez firmę w innym programie (atrapa KSeF: firma jest sprzedawcą)
        var xml = ReceivedInvoicesTests.ForeignInvoiceXml(nip, "1234563218", "STARY-PROGRAM/7/2026", 4);
        var stored = DateTimeOffset.UtcNow.AddMinutes(-10);
        var meta = new KsefInvoiceMetadata($"{nip}-20261030-0000000E2E01-00", "STARY-PROGRAM/7/2026", new DateOnly(2026, 10, 30),
            stored, stored, nip, "Pracownia Testowa E2E", 140m, 25m, 165m, "PLN", "hash-e2e-" + nip);
        lock (fx.App.Ksef.Received) fx.App.Ksef.Issued[nip] = [(meta, xml)];
        fx.App.Ksef.Hwm = DateTimeOffset.UtcNow;

        await page.ClickAsync("nav >> text=Faktury");
        await page.ClickAsync("button:has-text('Pobierz z KSeF wystawione poza aplikacją')");
        await Expect(page.Locator("[data-testid=import-result]")).ToContainTextAsync("Pobrano faktury wystawione poza aplikacją: 1");
        await Expect(page.Locator("tbody")).ToContainTextAsync("STARY-PROGRAM/7/2026");
        await Expect(page.Locator("tbody .ks-tag:has-text('spoza aplikacji')")).ToHaveCountAsync(1);
        await E2EFixture.ScreenshotAsync(page, "34-import-sprzedazy-z-ksef");

        await page.ClickAsync("tbody a:has-text('STARY-PROGRAM/7/2026')");
        await Expect(page.Locator("[data-testid=imported-info]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-testid=payment-panel]")).ToBeVisibleAsync();
        await Expect(page.Locator("text=Wyślij do KSeF")).ToHaveCountAsync(0);
    }

    [E2EFact]
    public async Task Pwa_AplikacjaDoInstalacji_ManifestIServiceWorker()
    {
        var page = await fx.NewPageAsync();
        await page.GotoAsync("/login");

        var manifestHref = await page.Locator("link[rel=manifest]").GetAttributeAsync("href");
        Assert.Equal("manifest.webmanifest", manifestHref);
        await Expect(page.Locator("meta[name=theme-color]")).ToHaveAttributeAsync("content", "#1d2733");

        // Service worker zarejestrowany (w wersji deweloperskiej bez pamięci podręcznej)
        var script = await page.EvaluateAsync<string>("async () => (await navigator.serviceWorker.ready).active.scriptURL");
        Assert.EndsWith("/service-worker.js", script);
        // Ekran telefonu: menu zwinięte pod przyciskiem, formularz faktury w jednej kolumnie
        await page.SetViewportSizeAsync(390, 844);
        await RegisterAsync(page);
        await CreateCompanyAsync(page, TestUsers.RandomNip());
        await page.GotoAsync("/");
        await Expect(page.Locator("h1")).ToHaveTextAsync("Pulpit");
        await E2EFixture.ScreenshotAsync(page, "35-telefon-pulpit");
        // Dolny pasek nawigacji na telefonie (D50): Pulpit, Faktury, +, Otrzymane, Więcej
        var bottomNav = page.Locator("nav[aria-label='Nawigacja dolna']");
        await Expect(bottomNav).ToBeVisibleAsync();
        await bottomNav.Locator("a:has-text('Faktury')").ClickAsync();
        await page.WaitForURLAsync(new Regex("/faktury$"));
        await bottomNav.Locator("a[aria-label='Wystaw fakturę']").ClickAsync();
        await page.WaitForURLAsync(new Regex("/faktury/nowa$"));
        await page.GotoAsync("/");
        await page.ClickAsync("button.navbar-toggler");
        await Expect(page.Locator("nav >> text=Nowa faktura")).ToBeVisibleAsync();
        await E2EFixture.ScreenshotAsync(page, "36-telefon-menu");
        await page.ClickAsync("nav >> text=Nowa faktura");
        await FillManualBuyerAsync(page, "Klient z telefonu", "1234563218");
        await FillItemAsync(page, 0, "Usługa", "1", "100");
        await Expect(page.Locator("[data-testid=total-gross]")).ToContainTextAsync("123,00");
        // Brak poziomego przewijania całej strony (tabela pozycji przewija się we własnym kontenerze)
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth + 1"));
    }

    [E2EFact]
    public async Task DostepKsiegowej_ZaproszenieIPrzyjecie_TrybTylkoDoOdczytu()
    {
        // Właściciel zaprasza księgową
        var owner = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(owner);
        var members = owner.Locator("[data-testid=company-members]");
        var accountantEmail = $"ksiegowa_{Guid.NewGuid():N}@biuro.example";
        await owner.FillAsync("#invite-email", accountantEmail);
        await owner.SelectOptionAsync("#invite-role", "Accountant");
        await members.Locator("button:has-text('Zaproś')").ClickAsync();
        var link = await members.Locator("[data-testid=invitation-link] code").InnerTextAsync();
        await Expect(members.Locator("[data-testid=members]")).ToContainTextAsync(accountantEmail);
        await E2EFixture.ScreenshotAsync(owner, "37-uzytkownicy-firmy");
        var mail = Assert.Single(await WaitForMailAsync(accountantEmail)); // e-mail z tym samym linkiem
        // Token we fragmencie (#) - przeglądarka nie wysyła go do serwera, nie trafia do logów (SEC-9)
        Assert.StartsWith("#token=", new Uri(link).Fragment);
        Assert.Contains(new Uri(link).Fragment, mail.Body);

        // Księgowa zakłada konto na zapraszany adres (z potwierdzeniem adresu) i otwiera link
        var accountant = await fx.NewPageAsync();
        await RegisterAsync(accountant, accountantEmail);
        var requests = new List<string>();
        accountant.Request += (_, r) => requests.Add(r.Url);
        await accountant.GotoAsync(new Uri(link).PathAndQuery + new Uri(link).Fragment);
        await Expect(accountant.Locator("[data-testid=invitation]")).ToContainTextAsync("Pracownia Testowa E2E");
        Assert.DoesNotContain(requests, url => url.Contains(new Uri(link).Fragment[7..])); // token nie trafia do serwera w adresie
        await accountant.ClickAsync("button:has-text('Przyjmij zaproszenie')");
        await Expect(accountant.Locator("h1")).ToHaveTextAsync("Pulpit");

        // Tryb księgowej: brak wystawiania, dane firmy tylko do podglądu
        await Expect(accountant.Locator("[data-testid=company-role]")).ToContainTextAsync("księgowa");
        await Expect(accountant.Locator("nav >> text=Nowa faktura")).ToHaveCountAsync(0);
        await accountant.ClickAsync("nav >> text=Faktury");
        await Expect(accountant.Locator("a:has-text('Nowa faktura')")).ToHaveCountAsync(0);
        await accountant.ClickAsync("nav >> text=Moja firma");
        await Expect(accountant.Locator("[data-testid=company-readonly]")).ToContainTextAsync("księgowa");
        await Expect(accountant.Locator("[data-testid=company-members]")).ToHaveCountAsync(0);
    }

    private async Task<List<FakturowanieKSeF.Api.Services.Email.OutgoingEmail>> WaitForMailAsync(string to)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (fx.App.Email.To(to).Count == 0 && DateTime.UtcNow < deadline) await Task.Delay(250);
        return fx.App.Email.To(to);
    }

    [E2EFact]
    public async Task PolitykaCsp_BezNaruszenNaGlownychStronach()
    {
        var page = await fx.NewPageAsync();
        var violations = new List<string>();
        page.Console += (_, msg) =>
        {
            if (msg.Text.Contains("Content Security Policy", StringComparison.OrdinalIgnoreCase)) violations.Add(msg.Text);
        };
        await page.AddInitScriptAsync("document.addEventListener('securitypolicyviolation', e => console.error('Content Security Policy: ' + e.violatedDirective + ' ' + e.blockedURI));");

        await NewUserWithCompanyAsync(page);
        foreach (var url in new[] { "/", "/faktury", "/faktury/nowa", "/faktury-otrzymane", "/kontrahenci", "/katalog", "/eksport", "/cykliczne", "/firma" })
        {
            await page.GotoAsync(url);
            await Expect(page.Locator("h1")).ToBeVisibleAsync();
        }
        // Kod QR 2FA (obraz data:) i wykresy SVG z atrybutami style
        await page.GotoAsync("/konto");
        await page.ClickAsync("button:has-text('Włącz logowanie dwuskładnikowe')");
        await Expect(page.Locator("img[alt^='Kod QR']")).ToBeVisibleAsync();
        Assert.True(await page.Locator("img[alt^='Kod QR']").EvaluateAsync<bool>("img => img.complete && img.naturalWidth > 0"));

        var csp = await page.EvaluateAsync<string?>("async () => (await fetch('/')).headers.get('content-security-policy')");
        Assert.NotNull(csp);
        Assert.Empty(violations);
    }

    [E2EFact]
    public async Task Motyw_PrzelacznikTrybuCiemnego_ZapamietanyPoOdswiezeniu()
    {
        var page = await fx.NewPageAsync();
        await RegisterAsync(page);
        await CreateCompanyAsync(page, TestUsers.RandomNip());
        await page.GotoAsync("/");
        var html = page.Locator("html");
        await Expect(html).ToHaveAttributeAsync("data-bs-theme", "light");

        // Tryb ciemny: inne tło strony i zapamiętanie wyboru po odświeżeniu (localStorage)
        await page.ClickAsync("[data-testid=theme-toggle]");
        await Expect(html).ToHaveAttributeAsync("data-bs-theme", "dark");
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(18, 24, 32)");
        await Expect(page.Locator("meta[name=theme-color]")).ToHaveAttributeAsync("content", "#1a2332");
        await E2EFixture.ScreenshotAsync(page, "38-tryb-ciemny");
        await page.ReloadAsync();
        await Expect(page.Locator("h1")).ToHaveTextAsync("Pulpit");
        await Expect(html).ToHaveAttributeAsync("data-bs-theme", "dark");

        await page.ClickAsync("[data-testid=theme-toggle]");
        await Expect(html).ToHaveAttributeAsync("data-bs-theme", "light");
        await Expect(page.Locator("body")).ToHaveCSSAsync("background-color", "rgb(244, 245, 247)");
    }

    [E2EFact]
    public async Task Pulpit_DoZrobienia_PodpowiadaNastepnyKrok_IListaJakoKartyNaTelefonie()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);
        var todo = page.Locator("[data-testid=todo]");

        // Bez tokenu KSeF pulpit prowadzi do konfiguracji
        await page.GotoAsync("/");
        await Expect(todo).ToContainTextAsync("Połącz firmę z KSeF");

        // Szkic faktury pojawia się jako sprawa do załatwienia z przejściem do listy szkiców
        await page.GotoAsync("/faktury/nowa");
        await FillManualBuyerAsync(page, "Nabywca Pulpitu", "1234563218");
        await FillItemAsync(page, 0, "Usługa", "1", "100");
        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await page.ClickAsync("nav >> text=Pulpit");
        await Expect(todo).ToContainTextAsync("1 szkic do wysłania do KSeF");
        await E2EFixture.ScreenshotAsync(page, "11-pulpit");
        await todo.Locator("a:has-text('Przejrzyj')").ClickAsync();
        await page.WaitForURLAsync(new Regex("/faktury\\?status=Draft$"));
        await Expect(page.Locator("[data-testid=status-tabs] button.active")).ToHaveTextAsync("Szkice");
        await Expect(page.Locator("tbody")).ToContainTextAsync("Nabywca Pulpitu");

        // Szata księgowa (D61): zaznaczenie wiersza - suma zaznaczonych w pasku stanu, akcje paska narzędzi
        await Expect(page.Locator("[data-testid=send-selected]")).ToBeDisabledAsync();
        await page.Locator(".ks-table tbody tr .mud-checkbox").First.ClickAsync();
        await Expect(page.Locator("[data-testid=selection-summary]")).ToContainTextAsync("Zaznaczono: 1");
        await Expect(page.Locator("[data-testid=selection-summary]")).ToContainTextAsync("123,00 PLN");
        await Expect(page.Locator("[data-testid=send-selected]")).ToBeEnabledAsync();
        await Expect(page.Locator(".ks-toolbar a:has-text('PDF')")).ToHaveAttributeAsync("href", new Regex("^api/invoices/\\d+/pdf$"));

        // Telefon: wiersz tabeli jako karta (bez nagłówka tabeli i bez poziomego przewijania strony)
        await page.SetViewportSizeAsync(390, 844);
        await Expect(page.Locator(".invoice-table thead")).ToBeHiddenAsync();
        await Expect(page.Locator("tbody tr").First).ToContainTextAsync("123,00");
        var wide = await page.EvaluateAsync<string>("() => { const w = window.innerWidth; const out=[]; document.querySelectorAll('body *').forEach(e => { const r = e.getBoundingClientRect(); if (r.right > w + 1 && r.width > 0) out.push(e.tagName + '.' + String(e.className).slice(0, 70) + ' ' + Math.round(r.right)); }); return document.documentElement.scrollWidth + ' ' + w + ' ' + out.slice(0, 10).join(' | '); }");
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth + 1"), wide);
    }

    // ------------------------------------------------------------------ szaty graficzne (D61)

    [E2EFact]
    public async Task SzataGraficzna_PrzelaczenieNaKlasycznaIZPowrotem()
    {
        var page = await fx.NewPageAsync();
        await NewUserWithCompanyAsync(page);

        // Domyślnie szata księgowa: zakładki modułów, arkusz MudBlazor włączony
        await page.GotoAsync("/faktury");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-skin", "ksiegowa");
        await Expect(page.Locator("nav.ks-modules")).ToBeVisibleAsync();
        Assert.False(await page.EvaluateAsync<bool>("() => document.querySelector('link[href*=\"MudBlazor.min.css\"]').disabled"));

        // Klasyczna: menu boczne, bez arkusza MudBlazor (jego globalny reset zniekształciłby wygląd); wybór przetrwa przeładowanie
        await page.SelectOptionAsync("[data-testid=skin-switch]", "Klasyczna");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-skin", "klasyczna");
        await Expect(page.Locator("aside.app-sidebar")).ToBeVisibleAsync();
        await Expect(page.Locator("nav.ks-modules")).ToHaveCountAsync(0);
        Assert.True(await page.EvaluateAsync<bool>("() => document.querySelector('link[href*=\"MudBlazor.min.css\"]').disabled"));
        await Expect(page.Locator("meta[name=theme-color]")).ToHaveAttributeAsync("content", new Regex("^#(047857|0b1114)$"));
        await page.ReloadAsync();
        await Expect(page.Locator("aside.app-sidebar")).ToBeVisibleAsync();
        await Expect(page).ToHaveURLAsync(new Regex("/faktury$"));

        // Powrót do szaty księgowej
        await page.SelectOptionAsync("[data-testid=skin-switch]", "Ksiegowa");
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-skin", "ksiegowa");
        await Expect(page.Locator("nav.ks-modules")).ToBeVisibleAsync();
    }

    /// <summary>Skrócony scenariusz w szacie klasycznej: wspólna logika z szatą księgową, inne znaczniki (D61).</summary>
    [E2EFact]
    public async Task SzataKlasyczna_WystawienieFakturyILista()
    {
        var page = await fx.NewPageAsync();
        await page.Context.AddInitScriptAsync("try { localStorage.setItem('ksef.skin', 'klasyczna'); } catch (e) { }");
        await NewUserWithCompanyAsync(page);
        await Expect(page.Locator("html")).ToHaveAttributeAsync("data-skin", "klasyczna");

        await page.ClickAsync("nav >> text=Nowa faktura");
        await page.WaitForURLAsync(new Regex("/faktury/nowa$"));
        await FillManualBuyerAsync(page, "Nabywca Klasyczny", "1234563218");
        var row = Row(page, 0);
        await row.Locator("input[aria-label^='Nazwa pozycji']").FillAsync("Usługa");
        await row.Locator("input[aria-label='Ilość']").FillAsync("2");
        await row.Locator("input[aria-label='Cena netto']").FillAsync("100");
        await row.Locator("select[aria-label='Stawka VAT']").SelectOptionAsync(nameof(VatRate.Rate8));
        await row.Locator("input[aria-label='Cena netto']").PressAsync("Tab");
        await Expect(page.Locator("[data-testid=total-gross]")).ToContainTextAsync("216,00");

        await page.ClickAsync("button[type=submit]");
        await page.WaitForURLAsync(new Regex("/faktury/\\d+$"));
        await Expect(page.Locator("h1")).ToContainTextAsync("FV/");

        await page.ClickAsync("nav >> text=Faktury");
        await Expect(page.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(page.Locator("tbody")).ToContainTextAsync("Nabywca Klasyczny");
        await Expect(page.Locator("tbody [data-testid=status-badge]")).ToHaveClassAsync(new Regex("pill"));
        await page.FillAsync("#q", "nie-ma-takiej");
        await page.WaitForURLAsync(new Regex("q=nie-ma-takiej"));
        await Expect(page.GetByText("Brak faktur spełniających kryteria.")).ToBeVisibleAsync();
    }
}
