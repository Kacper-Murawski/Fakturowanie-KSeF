using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FakturowanieKSeF.Api.Data;
using FakturowanieKSeF.Api.Services;
using FakturowanieKSeF.Contracts.Dtos;
using FakturowanieKSeF.Ksef;
using FakturowanieKSeF.Models;
using FakturowanieKSeF.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FakturowanieKSeF.Tests;

/// <summary>
/// Odporność wysyłki do KSeF (D58): brak duplikatów po utracie odpowiedzi (KSEF-1), odstępy ponowień i odrzucenie
/// niewysłanej faktury dopiero po 24 h (KSEF-5), „wymaga wyjaśnienia” zamiast wiecznego „w trakcie” (KSEF-3), kolejka
/// bez głodzenia (KSEF-4), kod 200 bez numeru (KSEF-15), duplikat 440, UPO przez 7 dni. Osobna instancja aplikacji -
/// testy przesuwają zegar o godziny i dni.
/// </summary>
public class KsefResilienceTests(KsefResilienceTests.ResilienceFactory factory) : IClassFixture<KsefResilienceTests.ResilienceFactory>
{
    public sealed class ResilienceFactory : ApiFactory;

    private sealed record LoginResponse(string AccessToken);

    /// <summary>Firma z tokenem KSeF i szkic faktury; zwraca e-mail (ponowne logowanie po przesunięciu zegara).</summary>
    private async Task<(string Email, int InvoiceId)> DraftAsync()
    {
        var email = $"ksef_{Guid.NewGuid():N}@example.com";
        var client = factory.CreateClient();
        await factory.RegisterConfirmedAsync(client, email);
        client = await LoginAsync(email);
        (await client.PutAsJsonAsync("/api/company", TestUsers.SampleCompany(TestUsers.RandomNip()))).EnsureSuccessStatusCode();
        (await client.PostAsync("/api/company/ksef/test-token", null)).EnsureSuccessStatusCode();
        var draft = (await (await client.PostAsJsonAsync("/api/invoices", TestUsers.SampleInvoice())).Content.ReadFromJsonAsync<InvoiceDto>())!;
        return (email, draft.Id);
    }

    private async Task<HttpClient> LoginAsync(string email)
    {
        var client = factory.CreateClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password = "Haslo123!" });
        login.EnsureSuccessStatusCode();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
        return client;
    }

    private async Task SendAsync(string email, int invoiceId)
    {
        var client = await LoginAsync(email);
        var invoice = (await client.GetFromJsonAsync<InvoiceDto>($"/api/invoices/{invoiceId}"))!;
        Assert.Equal(HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync($"/api/invoices/{invoiceId}/send", new SendInvoiceRequest { Version = invoice.Version })).StatusCode);
    }

    private async Task<(Invoice Invoice, KsefSubmission Submission)> StateAsync(int invoiceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var invoice = await db.Invoices.AsNoTracking().SingleAsync(i => i.Id == invoiceId);
        var submission = await db.KsefSubmissions.AsNoTracking().Where(s => s.InvoiceId == invoiceId).OrderByDescending(s => s.Id).FirstAsync();
        return (invoice, submission);
    }

    private int SentCount(int invoiceId, KsefSubmission submission) =>
        factory.Ksef.SentInvoices.Count(x => Convert.ToBase64String(SHA256.HashData(x.Xml)) == submission.InvoiceHash);

    /// <summary>Przebiegi usługi wysyłki do wyczerpania pracy, której czas już nadszedł.</summary>
    private async Task ProcessAsync()
    {
        for (var i = 0; i < 10 && await factory.ProcessKsefAsync() > 0; i++) { }
    }

    [Fact]
    public async Task OdpowiedzUtraconaPoPrzyjeciu_NieWysylaDrugiRaz_INieOznaczaOdrzuconej()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.FailAfterAccept = new HttpRequestException("Połączenie zerwane po wysłaniu");
        try
        {
            await factory.ProcessKsefAsync(); // KSeF przyjął fakturę, ale odpowiedź nie dotarła
        }
        finally
        {
            factory.Ksef.FailAfterAccept = null;
        }

        var (_, afterFailure) = await StateAsync(id);
        Assert.NotNull(afterFailure.SessionReferenceNumber); // numer sesji zapisany przed wysłaniem dokumentu
        Assert.Null(afterFailure.InvoiceReferenceNumber);
        Assert.True(afterFailure.NextAttemptAt > factory.Time.UtcDateTime); // kolejna próba z odstępem, nie od razu

        factory.Time.Advance(TimeSpan.FromMinutes(1));
        await ProcessAsync();

        var (invoice, submission) = await StateAsync(id);
        Assert.Equal(Contracts.InvoiceStatus.Accepted, invoice.Status);
        Assert.Equal(1, SentCount(id, submission)); // faktura odnaleziona w sesji - nie wysłana drugi raz
    }

    [Fact]
    public async Task BladPoOtwarciuSesji_FakturyNieMaWSesji_JestWyslanaPonownie()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.FailAfterSessionOpened = new HttpRequestException("Połączenie zerwane przed wysłaniem dokumentu");
        try
        {
            await factory.ProcessKsefAsync();
        }
        finally
        {
            factory.Ksef.FailAfterSessionOpened = null;
        }

        factory.Time.Advance(TimeSpan.FromMinutes(1));
        await ProcessAsync();

        var (invoice, submission) = await StateAsync(id);
        Assert.Equal(Contracts.InvoiceStatus.Accepted, invoice.Status);
        Assert.Equal(1, SentCount(id, submission)); // pierwsza próba nie dotarła - jedna faktura w KSeF
    }

    [Fact]
    public async Task AwariaPrzedWyslaniem_PonawianaZOdstepem_OdrzuconaDopieroPo24h()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.SendFailure = new HttpRequestException("Brak połączenia z KSeF");
        try
        {
            await factory.ProcessKsefAsync();
            var (_, first) = await StateAsync(id);
            Assert.Equal(1, first.FailedAttempts);
            Assert.Equal(factory.Time.UtcDateTime + KsefSubmissionProcessor.RetryDelays[0], first.NextAttemptAt);
            Assert.Contains("Brak połączenia", first.LastError);

            // Przebieg przed upływem odstępu nie ponawia (dawniej: co 3 s i odrzucenie po ok. 30 s)
            await factory.ProcessKsefAsync();
            Assert.Equal(1, (await StateAsync(id)).Submission.FailedAttempts);

            // 12 godzin awarii - nadal w trakcie
            for (var i = 0; i < 12; i++)
            {
                factory.Time.Advance(TimeSpan.FromHours(1));
                await ProcessAsync();
            }
            Assert.Equal(Contracts.InvoiceStatus.Pending, (await StateAsync(id)).Invoice.Status);

            // Po 24 godzinach - faktura na pewno nie trafiła do KSeF, wysyłka przerwana
            for (var i = 0; i < 13; i++)
            {
                factory.Time.Advance(TimeSpan.FromHours(1));
                await ProcessAsync();
            }
            var (invoice, submission) = await StateAsync(id);
            Assert.Equal(Contracts.InvoiceStatus.Rejected, invoice.Status);
            Assert.Contains("24 godziny", submission.StatusDescription);
        }
        finally
        {
            factory.Ksef.SendFailure = null;
        }
    }

    [Fact]
    public async Task AwariaPoWyslaniu_NigdyOdrzucona_Po24hWymagaWyjasnienia_PotemPrzyjeta()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.StatusFailure = new HttpRequestException("KSeF niedostępny");
        try
        {
            await ProcessAsync(); // faktura wysłana, odpytanie o status się nie udaje
            for (var i = 0; i < 26; i++)
            {
                factory.Time.Advance(TimeSpan.FromHours(1));
                await ProcessAsync();
            }

            var (invoice, submission) = await StateAsync(id);
            Assert.Equal(Contracts.InvoiceStatus.Pending, invoice.Status); // KSeF mógł ją przyjąć - nigdy Rejected (D25)
            Assert.NotNull(submission.NeedsAttentionSince);
            Assert.NotNull(submission.NextAttemptAt); // nadal sprawdzana automatycznie
        }
        finally
        {
            factory.Ksef.StatusFailure = null;
        }

        factory.Time.Advance(TimeSpan.FromHours(1));
        await ProcessAsync();
        var (accepted, done) = await StateAsync(id);
        Assert.Equal(Contracts.InvoiceStatus.Accepted, accepted.Status);
        Assert.Null(done.NeedsAttentionSince);
    }

    [Fact]
    public async Task PrzetwarzanieDluzejNiz24h_WymagaWyjasnienia_IRecznieSprawdzPonownie()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.ProcessingForever = true;
        try
        {
            await ProcessAsync();
            // Odpytywanie z rosnącym odstępem - w godzinę kilkanaście zapytań zamiast 1200 (co 3 s)
            var polls = 0;
            for (var i = 0; i < 60; i++)
            {
                factory.Time.Advance(TimeSpan.FromMinutes(1));
                polls += await factory.ProcessKsefAsync();
            }
            Assert.InRange(polls, 1, 20);

            factory.Time.Advance(TimeSpan.FromHours(24));
            await ProcessAsync();
            var (invoice, submission) = await StateAsync(id);
            Assert.Equal(Contracts.InvoiceStatus.Pending, invoice.Status);
            Assert.NotNull(submission.NeedsAttentionSince);
            Assert.Contains("24 godzin", submission.StatusDescription);

            var client = await LoginAsync(email);
            var details = (await client.GetFromJsonAsync<InvoiceDto>($"/api/invoices/{id}"))!;
            Assert.True(details.LastSubmission!.NeedsAttention);
        }
        finally
        {
            factory.Ksef.ProcessingForever = false;
        }

        // Ręczne „Sprawdź ponownie w KSeF” - od razu, bez czekania na kolejną automatyczną próbę
        // (nie częściej niż co 30 s od ostatniego sprawdzenia)
        factory.Time.Advance(TimeSpan.FromMinutes(1));
        var user = await LoginAsync(email);
        Assert.Equal(HttpStatusCode.NoContent, (await user.PostAsync($"/api/invoices/{id}/ksef-check", null)).StatusCode);
        Assert.Equal(Contracts.InvoiceStatus.Accepted, (await StateAsync(id)).Invoice.Status);
        // Zbyt częste ręczne sprawdzanie - odmowa
        Assert.Equal(HttpStatusCode.TooManyRequests, (await user.PostAsync($"/api/invoices/{id}/ksef-check", null)).StatusCode);
    }

    [Fact]
    public async Task Status200BezNumeruKsef_NieJestOdrzuceniem()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.StatusResponses.Enqueue(new KsefInvoiceStatus(200, "Sukces", [], null, null));
        await factory.ProcessKsefAsync(); // wysłanie
        await factory.ProcessKsefAsync(); // 200 bez numeru - nadal w toku (dawniej: Rejected)
        Assert.Equal(Contracts.InvoiceStatus.Pending, (await StateAsync(id)).Invoice.Status);

        factory.Time.Advance(TimeSpan.FromMinutes(1));
        await ProcessAsync();
        Assert.Equal(Contracts.InvoiceStatus.Accepted, (await StateAsync(id)).Invoice.Status);
    }

    [Fact]
    public async Task Duplikat440_WymagaWyjasnienia_AImportUzupelniaNumerKsef()
    {
        factory.Ksef.DetectDuplicates = true;
        try
        {
            await DuplicateScenarioAsync();
        }
        finally
        {
            factory.Ksef.DetectDuplicates = false;
        }
    }

    private async Task DuplicateScenarioAsync()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.FailAfterAccept = new HttpRequestException("Połączenie zerwane po wysłaniu");
        await factory.ProcessKsefAsync();
        factory.Ksef.FailAfterAccept = null;

        // Ta sama faktura dotarła już wcześniej (np. inna sesja) - symulacja: dokument przyjęty w KSeF poza zapisaną sesją
        var (_, lost) = await StateAsync(id);
        var xml = factory.Ksef.SentInvoices.Last(x => Convert.ToBase64String(SHA256.HashData(x.Xml)) == lost.InvoiceHash);
        lock (factory.Ksef.Sessions) factory.Ksef.Sessions[lost.SessionReferenceNumber!].Clear();
        factory.Time.Advance(TimeSpan.FromMinutes(1));
        await ProcessAsync(); // brak w sesji → wysłana ponownie → KSeF: 440 duplikat

        var (pending, duplicate) = await StateAsync(id);
        Assert.Equal(Contracts.InvoiceStatus.Pending, pending.Status); // nie Rejected
        Assert.NotNull(duplicate.NeedsAttentionSince);
        Assert.Contains("duplikat", duplicate.StatusDescription);

        // Import faktur wystawionych dopasowuje dokument po skrócie i uzupełnia numer KSeF
        var ksefNumber = $"{xml.Nip}-20261110-{Random.Shared.NextInt64(0, 0xFFFFFFFFFFFF):X12}-00";
        var stored = factory.Time.GetUtcNow().AddMinutes(-1);
        lock (factory.Ksef.Received)
        {
            if (!factory.Ksef.Issued.TryGetValue(xml.Nip, out var list)) factory.Ksef.Issued[xml.Nip] = list = [];
            list.Add((new KsefInvoiceMetadata(ksefNumber, pending.Number, pending.IssueDate, stored, stored, xml.Nip, "Moja Firma",
                0, 0, 0, "PLN", duplicate.InvoiceHash), Encoding.UTF8.GetString(xml.Xml)));
        }
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var company = await db.Companies.SingleAsync(c => c.Id == pending.CompanyId);
            await scope.ServiceProvider.GetRequiredService<IssuedInvoiceImport>().SyncAsync(company);
        }

        var (invoice, submission) = await StateAsync(id);
        Assert.Equal(Contracts.InvoiceStatus.Accepted, invoice.Status);
        Assert.Equal(ksefNumber, invoice.KsefNumber);
        Assert.Null(submission.NeedsAttentionSince);
        using (var scope = factory.Services.CreateScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Invoices.CountAsync(i => i.KsefNumber == ksefNumber));
    }

    [Fact]
    public async Task OczekujaceWysylki_NieBlokujaNowych()
    {
        // Wysyłki czekające na kolejną próbę (awaria odpytania) nie zajmują przebiegu - nowa faktura idzie od razu (KSEF-4)
        var waiting = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            var (e, invoiceId) = await DraftAsync();
            await SendAsync(e, invoiceId);
            waiting.Add(invoiceId);
        }
        factory.Ksef.StatusFailure = new HttpRequestException("KSeF niedostępny");
        try
        {
            await ProcessAsync();
            var (email, id) = await DraftAsync();
            await SendAsync(email, id);
            Assert.Equal(1, await factory.ProcessKsefAsync()); // tylko nowa - pozostałe czekają na swój termin
            Assert.NotNull((await StateAsync(id)).Submission.InvoiceReferenceNumber);
        }
        finally
        {
            factory.Ksef.StatusFailure = null;
        }
    }

    [Fact]
    public async Task UsuniecieTokenu_PrzyWysylceWToku_Zwraca409()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        var client = await LoginAsync(email);

        var blocked = await client.DeleteAsync("/api/company/ksef/token");
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Contains("w trakcie wysyłki", await blocked.Content.ReadAsStringAsync());

        await ProcessAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/company/ksef/token")).StatusCode);
    }

    [Fact]
    public async Task UpoNiegotowe_FakturaPrzyjeta_UpoPobieraneRzadziej_Po7DniachTylkoRecznie()
    {
        var (email, id) = await DraftAsync();
        await SendAsync(email, id);
        factory.Ksef.UpoReady = false;
        try
        {
            await ProcessAsync();
            var (invoice, submission) = await StateAsync(id);
            Assert.Equal(Contracts.InvoiceStatus.Accepted, invoice.Status);
            Assert.Null(submission.UpoXml);
            Assert.True(submission.NextAttemptAt > factory.Time.UtcDateTime);

            for (var i = 0; i < 8; i++)
            {
                factory.Time.Advance(TimeSpan.FromDays(1));
                await ProcessAsync();
            }
            Assert.Null((await StateAsync(id)).Submission.NextAttemptAt); // automatyczne próby zakończone
        }
        finally
        {
            factory.Ksef.UpoReady = true;
        }

        var client = await LoginAsync(email);
        Assert.False((await client.GetFromJsonAsync<InvoiceDto>($"/api/invoices/{id}"))!.LastSubmission!.AutoChecking);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/invoices/{id}/ksef-check", null)).StatusCode);
        Assert.NotNull((await StateAsync(id)).Submission.UpoXml);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, true)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    [InlineData(HttpStatusCode.ServiceUnavailable, false)]
    public void Uwierzytelnianie_OdrzucenieTokenuTylkoDla400_401_403(HttpStatusCode status, bool rejection) =>
        Assert.Equal(rejection, KsefGateway.IsDefiniteAuthRejection(status)); // 429/5xx - błąd przejściowy (KSEF-11)

    [Fact]
    public void OdstepOdpytywania_RosnieZCzasemOczekiwania_NajwyzejGodzina()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), KsefSubmissionProcessor.PollDelay(TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMinutes(2), KsefSubmissionProcessor.PollDelay(TimeSpan.FromMinutes(10)));
        Assert.Equal(TimeSpan.FromHours(1), KsefSubmissionProcessor.PollDelay(TimeSpan.FromDays(2)));
        Assert.Equal(TimeSpan.FromHours(1), KsefSubmissionProcessor.RetryDelays[^1]);
    }
}
