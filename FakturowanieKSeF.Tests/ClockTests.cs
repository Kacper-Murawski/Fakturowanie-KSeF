using System.Net.Http.Json;
using FakturowanieKSeF.Contracts.Dtos;
using FakturowanieKSeF.Tests.Infrastructure;

namespace FakturowanieKSeF.Tests;

/// <summary>
/// Zegar aplikacji w testach (TST-1, TST-2): wynik testów nie zależy od dnia uruchomienia, a upływ czasu jest
/// symulowany zegarem testowym zamiast przestawiania dat w bazie. Osobna instancja aplikacji - przesuwanie zegara
/// nie wpływa na inne klasy testów.
/// </summary>
public class ClockTests(ClockTests.ClockFactory factory) : IClassFixture<ClockTests.ClockFactory>
{
    public sealed class ClockFactory : ApiFactory;

    [Fact]
    public async Task ZegarZatrzymany_SerwerIDaneTestoweTenSamDzien_UplywCzasuPrzezAdvance()
    {
        Assert.Equal(new DateOnly(2026, 11, 10), factory.Time.Today);
        var email = $"zegar_{Guid.NewGuid():N}@example.com";
        var client = factory.CreateClient();
        await factory.RegisterConfirmedAsync(client, email);
        await LoginAsync(client, email);
        (await client.PutAsJsonAsync("/api/company", TestUsers.SampleCompany(TestUsers.RandomNip()))).EnsureSuccessStatusCode();
        (await client.PostAsync("/api/company/ksef/test-token", null)).EnsureSuccessStatusCode();

        // Numer faktury liczony przez serwer według zegara aplikacji (listopad 2026), nie dnia uruchomienia testów
        var next = await client.GetFromJsonAsync<Dictionary<string, string>>("/api/invoices/next-number");
        Assert.EndsWith("/11/2026", next!["number"]);

        // Faktura z terminem 15.11.2026: 10.11 w terminie, po 6 dniach - po terminie
        var invoice = await factory.AcceptedInvoiceAsync(client);
        async Task<int[]> Overdue() =>
            (await client.GetFromJsonAsync<PagedResult<InvoiceListItemDto>>("/api/invoices?payment=Overdue"))!.Items.Select(i => i.Id).ToArray();

        Assert.Empty(await Overdue());
        factory.Time.Advance(TimeSpan.FromDays(6));
        await LoginAsync(client, email); // token dostępu (15 min) wygasł razem z upływem czasu
        Assert.Equal([invoice.Id], await Overdue());
    }

    private sealed record LoginResponse(string AccessToken);

    private static async Task LoginAsync(HttpClient client, string email)
    {
        client.DefaultRequestHeaders.Authorization = null;
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Haslo123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",
            (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
    }
}
