using System.Net;
using System.Text;
using FakturowanieKSeF.Api.Data;
using FakturowanieKSeF.Ksef;
using FakturowanieKSeF.Models;
using KSeF.Client.Core.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace FakturowanieKSeF.Api.Services;

/// <summary>
/// Przetwarzanie wysyłek faktur do KSeF - maszyna stanów, której każdy krok jest zapisywany w bazie
/// (restart serwera niczego nie gubi; kolejny przebieg kontynuuje od ostatniego zapisanego kroku):
/// <code>
/// [1] brak numeru referencyjnego   → otwarcie sesji (numer sesji zapisany PRZED wysłaniem dokumentu), wysłanie faktury
///     ├─ odpowiedź utracona → kolejna próba najpierw szuka faktury w zapisanej sesji po skrócie (KSEF-1)
///     └─ brak w sesji          → faktura na pewno nie dotarła - wysyłana ponownie
/// [2] w toku (100/150, 200 bez numeru) → odpytanie o status z rosnącym odstępem
///     ├─ 200 + numer KSeF → przyjęta, zamknięcie sesji
///     ├─ 440 duplikat     → faktura już jest w KSeF - „wymaga wyjaśnienia”, numer uzupełnia import (D44)
///     └─ ≥ 400            → odrzucona (błąd treści faktury)
/// [3] przyjęta, brak UPO   → pobieranie UPO z rosnącym odstępem przez 7 dni, potem tylko ręcznie
/// </code>
/// Zasada bezpieczeństwa (D25): faktury, która mogła już trafić do KSeF, nigdy nie oznaczamy jako odrzuconej z powodu
/// własnego błędu komunikacji - zamiast tego „wymaga wyjaśnienia” (D58). Każda wysyłka ma własny czas kolejnej próby,
/// więc wysyłki czekające (UPO, awarie) nie blokują nowych (KSEF-4).
/// </summary>
public sealed class KsefSubmissionProcessor(
    AppDbContext db,
    IKsefGateway gateway,
    KsefTokenProtector tokenProtector,
    TimeProvider time,
    ILogger<KsefSubmissionProcessor> logger)
{
    /// <summary>Faktura, której nie udało się wysłać (na pewno nie trafiła do KSeF) - odrzucana po takim czasie prób.</summary>
    public static readonly TimeSpan SendGiveUpAfter = TimeSpan.FromHours(24);

    /// <summary>Po takim czasie bez statusu końcowego wysyłka „wymaga wyjaśnienia” (nadal odpytywana).</summary>
    public static readonly TimeSpan NeedsAttentionAfter = TimeSpan.FromHours(24);

    /// <summary>Jak długo automatycznie odpytujemy KSeF (status bez końca, UPO) - później tylko ręcznie.</summary>
    public static readonly TimeSpan UpoRetrievalWindow = TimeSpan.FromDays(7);

    /// <summary>Odstępy kolejnych prób po błędzie komunikacji (potem co godzinę) - D58.</summary>
    public static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30), TimeSpan.FromHours(1)
    ];

    public async Task<int> ProcessAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var due = await db.KsefSubmissions
            .Include(s => s.Invoice).ThenInclude(i => i.Company)
            .Where(s => s.NextAttemptAt != null && s.NextAttemptAt <= now)
            .OrderBy(s => s.NextAttemptAt).ThenBy(s => s.Id)
            .Take(50)
            .ToListAsync(ct);

        foreach (var submission in due) await ProcessOneAsync(submission, ct);
        return due.Count;
    }

    /// <summary>
    /// Natychmiastowy krok jednej wysyłki - „Sprawdź ponownie w KSeF” / „Pobierz UPO” (także po wstrzymaniu
    /// automatycznych prób). Zwraca <c>false</c>, gdy wysyłka jest już zakończona i ma UPO (nie ma czego sprawdzać).
    /// </summary>
    public async Task<bool> CheckNowAsync(int submissionId, CancellationToken ct = default)
    {
        var submission = await db.KsefSubmissions.Include(s => s.Invoice).ThenInclude(i => i.Company)
            .SingleAsync(s => s.Id == submissionId, ct);
        if (submission.CompletedAt is not null && (submission.KsefNumber is null || submission.UpoXml is not null)
            && submission.NeedsAttentionSince is null)
            return false;
        await ProcessOneAsync(submission, ct);
        return true;
    }

    private async Task ProcessOneAsync(KsefSubmission submission, CancellationToken ct)
    {
        submission.LastAttemptAt = time.GetUtcNow().UtcDateTime;
        try
        {
            await StepAsync(submission, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            RecordFailure(submission, ex);
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // Błąd zapisu jednej wysyłki nie może zatrzymać kolejki pozostałych (ISO-2); zmiany tej wysyłki są
            // odrzucane, a jej stan w bazie pozostaje jak przed przebiegiem - kolejny przebieg spróbuje ponownie
            logger.LogError(ex, "Nie udało się zapisać stanu wysyłki {SubmissionId} faktury {InvoiceId}", submission.Id, submission.InvoiceId);
            await Infrastructure.DbErrors.DiscardChangesAsync(db, ct);
        }
    }

    private async Task StepAsync(KsefSubmission s, CancellationToken ct)
    {
        var invoice = s.Invoice;
        var company = invoice.Company;
        var nip = invoice.Seller.Nip!;
        var now = time.GetUtcNow().UtcDateTime;

        if (company.KsefTokenEncrypted is null)
            throw new KsefAuthenticationException("Firma nie ma skonfigurowanego tokenu KSeF.");
        var token = tokenProtector.Unprotect(company.KsefTokenEncrypted);

        // [1] Wysłanie
        if (s.InvoiceReferenceNumber is null)
        {
            // Odpowiedź na wcześniejszą wysyłkę nie dotarła - najpierw sprawdzamy, czy faktura jest w zapisanej sesji (KSEF-1)
            if (s.SessionReferenceNumber is { } session)
            {
                if (await gateway.FindSessionInvoiceAsync(nip, token, session, s.InvoiceHash, ct) is { } found)
                {
                    MarkSent(s, session, found, now, "Faktura odnaleziona w sesji KSeF po utracie odpowiedzi - nie wysłano jej ponownie.");
                    return;
                }
                s.SessionReferenceNumber = null; // w tej sesji faktury nie ma - na pewno nie dotarła
            }

            var sent = await gateway.SendInvoiceAsync(nip, token, Encoding.UTF8.GetBytes(s.SentXml), async sessionRef =>
            {
                // Zapis numeru sesji przed wysłaniem dokumentu - po utracie odpowiedzi będzie wiadomo, gdzie szukać
                s.SessionReferenceNumber = sessionRef;
                await db.SaveChangesAsync(ct);
            }, ct);
            MarkSent(s, sent.SessionReferenceNumber, sent.InvoiceReferenceNumber, now, "Faktura przyjęta do przetwarzania przez KSeF.");
            return;
        }

        // [2] Status przetwarzania
        if (s.CompletedAt is null)
        {
            var status = await gateway.GetInvoiceStatusAsync(nip, token, s.SessionReferenceNumber!, s.InvoiceReferenceNumber, ct);
            s.StatusCode = status.Code;
            s.StatusDescription = Truncate(status.Description, 500);
            s.StatusDetails = status.Details.Count > 0 ? string.Join('\n', status.Details) : null;
            s.LastError = null;
            s.FailedAttempts = 0;

            if (status.IsProcessing)
            {
                if (now - s.SentAt >= NeedsAttentionAfter)
                    NeedsAttention(s, now, "KSeF nie zakończył przetwarzania faktury w ciągu 24 godzin. Aplikacja nadal sprawdza jej stan; "
                                           + "możesz też sprawdzić ją ręcznie lub w Aplikacji Podatnika KSeF.");
                s.NextAttemptAt = now - s.SentAt >= UpoRetrievalWindow ? null : now + PollDelay(now - s.SentAt);
                return;
            }

            if (status.IsDuplicate)
            {
                // Ten sam dokument jest już w KSeF (np. wcześniejsza wysyłka, której odpowiedź nie dotarła). NIE odrzucamy -
                // numer KSeF uzupełni import faktur wystawionych (dopasowanie po skrócie dokumentu, D44)
                NeedsAttention(s, now, "KSeF zgłosił duplikat - ta faktura jest już w KSeF. Numer KSeF zostanie uzupełniony "
                                       + "przy najbliższym pobraniu faktur wystawionych z KSeF.");
                s.CompletedAt = now;
                s.NextAttemptAt = null;
                await CloseSessionQuietlyAsync(nip, token, s, ct);
                return;
            }

            s.CompletedAt = now;
            if (status.IsAccepted)
            {
                s.KsefNumber = status.KsefNumber;
                s.KsefAssignedAt = status.AcceptedAt?.UtcDateTime ?? now;
                s.NeedsAttentionSince = null;
                s.NextAttemptAt = now; // UPO - od razu
                invoice.Status = Contracts.InvoiceStatus.Accepted;
                invoice.KsefNumber = status.KsefNumber;
                invoice.KsefAcceptedAt = s.KsefAssignedAt;
                logger.LogInformation("Faktura {InvoiceId} przyjęta w KSeF: {KsefNumber}", invoice.Id, status.KsefNumber);
            }
            else
            {
                s.NeedsAttentionSince = null;
                s.NextAttemptAt = null;
                invoice.Status = Contracts.InvoiceStatus.Rejected;
                logger.LogWarning("Faktura {InvoiceId} odrzucona przez KSeF: {Code} {Description}", invoice.Id, status.Code, status.Description);
            }

            await CloseSessionQuietlyAsync(nip, token, s, ct);
            return;
        }

        // [3] UPO
        if (s.KsefNumber is not null && s.UpoXml is null)
        {
            var upo = await gateway.GetUpoAsync(nip, token, s.SessionReferenceNumber!, s.KsefNumber, ct);
            if (upo is not null)
            {
                s.UpoXml = upo;
                s.NextAttemptAt = null;
                return;
            }
            var waiting = now - (s.KsefAssignedAt ?? s.SentAt);
            // Po 7 dniach bez UPO - tylko ręcznie („Pobierz UPO”); faktura jest przyjęta niezależnie od UPO
            s.NextAttemptAt = waiting >= UpoRetrievalWindow ? null : now + PollDelay(waiting, TimeSpan.FromMinutes(1));
            return;
        }

        s.NextAttemptAt = null;
    }

    private static void MarkSent(KsefSubmission s, string session, string reference, DateTime now, string description)
    {
        s.SessionReferenceNumber = session;
        s.InvoiceReferenceNumber = reference;
        s.StatusCode = KsefInvoiceStatus.Processing;
        s.StatusDescription = description;
        s.LastError = null;
        s.FailedAttempts = 0;
        s.NextAttemptAt = now; // pierwsze odpytanie o status - od razu
    }

    /// <summary>
    /// Odstęp kolejnego odpytania, rosnący z czasem oczekiwania (ok. 1/5 dotychczasowego czasu): krótko na początku,
    /// najwyżej co godzinę - KSeF nie jest odpytywany co kilka sekund przez wiele dni (KSEF-5).
    /// </summary>
    public static TimeSpan PollDelay(TimeSpan waiting, TimeSpan? minimum = null)
    {
        var min = minimum ?? TimeSpan.FromSeconds(5);
        var delay = waiting / 5;
        return delay < min ? min : delay > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : delay;
    }

    private void NeedsAttention(KsefSubmission s, DateTime now, string description)
    {
        s.NeedsAttentionSince ??= now;
        s.StatusDescription = Truncate(description, 500);
    }

    private async Task CloseSessionQuietlyAsync(string nip, string token, KsefSubmission s, CancellationToken ct)
    {
        try
        {
            await gateway.CloseSessionAsync(nip, token, s.SessionReferenceNumber!, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Sesja wygaśnie sama; brak zamknięcia opóźnia jedynie wygenerowanie UPO
            logger.LogWarning(ex, "Nie udało się zamknąć sesji KSeF {Session}", s.SessionReferenceNumber);
        }
    }

    private void RecordFailure(KsefSubmission s, Exception ex)
    {
        var now = time.GetUtcNow().UtcDateTime;
        s.FailedAttempts++;
        s.LastError = Truncate(PublicError(ex), 1000);
        logger.LogWarning(ex, "Błąd komunikacji z KSeF (wysyłka {SubmissionId}, próba {Attempt})", s.Id, s.FailedAttempts);

        // Kolejna próba z rosnącym odstępem; przy limicie żądań KSeF (429) - nie wcześniej niż za minutę
        var delay = RetryDelays[Math.Min(s.FailedAttempts - 1, RetryDelays.Length - 1)];
        if (ex is KsefApiException { StatusCode: HttpStatusCode.TooManyRequests } && delay < TimeSpan.FromMinutes(1))
            delay = TimeSpan.FromMinutes(1);
        s.NextAttemptAt = now + delay;

        // Przerwanie wysyłki jest dopuszczalne WYŁĄCZNIE, gdy faktura na pewno nie trafiła do KSeF
        var notSentYet = s.InvoiceReferenceNumber is null && s.SessionReferenceNumber is null && s.CompletedAt is null;
        if (notSentYet && (ex is KsefAuthenticationException || now - s.SentAt >= SendGiveUpAfter))
        {
            s.CompletedAt = now;
            s.NextAttemptAt = null;
            s.StatusDescription = ex is KsefAuthenticationException
                ? "Nie wysłano: " + ex.Message
                : "Nie wysłano: KSeF był niedostępny przez 24 godziny. Spróbuj ponownie później.";
            s.Invoice.Status = Contracts.InvoiceStatus.Rejected;
            return;
        }

        // Faktura mogła trafić do KSeF: brak lub odrzucenie tokenu, albo błędy przez 24 h - wymaga wyjaśnienia (KSEF-3)
        if (!notSentYet && s.CompletedAt is null
            && (ex is KsefAuthenticationException || now - s.SentAt >= NeedsAttentionAfter))
            NeedsAttention(s, now, ex is KsefAuthenticationException
                ? "Faktura mogła już trafić do KSeF, ale nie można sprawdzić jej stanu: " + ex.Message
                  + " Popraw token w ustawieniach firmy - aplikacja dokończy sprawdzanie."
                : "Od 24 godzin nie udaje się sprawdzić stanu faktury w KSeF. Aplikacja próbuje dalej; możesz też sprawdzić ją ręcznie.");
    }

    /// <summary>Opis błędu dla użytkownika - bez adresów i szczegółów infrastruktury (SEC-8).</summary>
    private static string PublicError(Exception ex) => ex switch
    {
        KsefAuthenticationException => ex.Message,
        KsefApiException { StatusCode: HttpStatusCode.TooManyRequests } => "KSeF ogranicza liczbę zapytań - kolejna próba za chwilę.",
        KsefApiException api => $"KSeF zwrócił błąd ({(int)api.StatusCode}) - kolejna próba za chwilę.",
        HttpRequestException or TaskCanceledException or TimeoutException => "Brak połączenia z KSeF - kolejna próba za chwilę.",
        _ => ex.Message
    };

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
