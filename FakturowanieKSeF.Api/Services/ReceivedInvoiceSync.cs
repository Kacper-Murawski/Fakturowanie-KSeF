using FakturowanieKSeF.Api.Data;
using FakturowanieKSeF.Api.Infrastructure;
using FakturowanieKSeF.Contracts.Dtos;
using FakturowanieKSeF.Ksef;
using FakturowanieKSeF.Models;
using Microsoft.EntityFrameworkCore;

namespace FakturowanieKSeF.Api.Services;

/// <summary>
/// Przyrostowa synchronizacja faktur otrzymanych (zakupowych) z KSeF według zaleceń MF (scenariusz „do HWM”):
/// <list type="number">
/// <item>zapytanie o metadane faktur, w których firma jest nabywcą, od punktu kontrolnego
///   (<see cref="Company.ReceivedInvoicesSyncedUntil"/>) do HWM - momentu, do którego KSeF gwarantuje kompletność,</item>
/// <item>pobranie XML każdej nowej faktury i zapis w lokalnej bazie (deduplikacja po numerze KSeF),</item>
/// <item>przesunięcie punktu kontrolnego - do HWM po pełnym przejściu albo do ostatniej przetworzonej faktury,
///   gdy synchronizacja została przerwana (limit zapytań, błąd).</item>
/// </list>
/// Budżet zapytań na jedną synchronizację mieści się w limitach API KSeF (20 zapytań o metadane i 64 pobrania
/// faktur na godzinę); pozostałe faktury zostaną pobrane w kolejnym przebiegu.
/// </summary>
public sealed class ReceivedInvoiceSync(
    AppDbContext db,
    IKsefGateway gateway,
    KsefTokenProtector tokenProtector,
    TimeProvider time,
    IConfiguration configuration,
    FakturowanieKSeF.Api.Services.Email.ReceivedInvoiceNotifier notifier,
    ILogger<ReceivedInvoiceSync> logger)
{
    public const int PageSize = 100;
    public const int MaxPagesPerSync = 3;
    public const int MaxDownloadsPerSync = 40;

    /// <summary>Przy pierwszej synchronizacji pobierane są faktury z tylu ostatnich dni.</summary>
    private int InitialDays => configuration.GetValue("Ksef:Receive:InitialDays", 30);

    public async Task<SyncResultDto> SyncAsync(Company company, CancellationToken ct = default)
    {
        if (company.KsefTokenEncrypted is null)
            throw new KsefAuthenticationException("Firma nie ma skonfigurowanego tokenu KSeF.");

        var now = time.GetUtcNow();
        var from = company.ReceivedInvoicesSyncedUntil is { } synced
            ? new DateTimeOffset(DateTime.SpecifyKind(synced, DateTimeKind.Utc))
            : now.AddDays(-InitialDays);

        // Chwila synchronizacji zapisana od razu - także gdy dalej wystąpi błąd, firma wraca do kolejki po zwykłym
        // odstępie (15 min), a nie przy każdym przebiegu usługi (KSEF-6)
        company.ReceivedInvoicesLastSyncAt = now.UtcDateTime;
        await db.SaveChangesAsync(ct);
        DateTimeOffset? checkpoint = null; // data trwałego zapisu, do której wszystko jest już w bazie
        var downloaded = 0;
        var complete = false;
        List<ReceivedInvoice> added = [];

        try
        {
            // Odszyfrowanie w bloku try: nieczytelny token (np. utracony klucz) to błąd tej firmy zapisany przy niej
            var token = tokenProtector.Unprotect(company.KsefTokenEncrypted);
            for (var pageNo = 0; pageNo < MaxPagesPerSync; pageNo++)
            {
                var page = await gateway.QueryReceivedInvoicesAsync(company.Nip, token, from, pageNo, PageSize, ct);
                logger.LogInformation("KSeF: faktury otrzymane firmy {CompanyId} od {From:o}, strona {Page}: {Count} faktur, HWM {Hwm:o}, kolejne strony: {HasMore}",
                    company.Id, from, pageNo, page.Invoices.Count, page.PermanentStorageHwmDate, page.HasMore);
                var budgetExhausted = false;

                foreach (var meta in page.Invoices)
                {
                    var known = await db.ReceivedInvoices.AnyAsync(r => r.CompanyId == company.Id && r.KsefNumber == meta.KsefNumber, ct);
                    if (!known)
                    {
                        if (downloaded >= MaxDownloadsPerSync)
                        {
                            budgetExhausted = true;
                            break;
                        }

                        var xml = await gateway.DownloadInvoiceAsync(company.Nip, token, meta.KsefNumber, ct);
                        var received = new ReceivedInvoice
                        {
                            CompanyId = company.Id,
                            KsefNumber = meta.KsefNumber,
                            InvoiceNumber = Truncate(meta.InvoiceNumber, 256),
                            SellerNip = Truncate(meta.SellerNip, 10),
                            SellerName = Truncate(meta.SellerName, 250),
                            IssueDate = meta.IssueDate,
                            DueDate = ReadDueDate(xml),
                            Currency = Truncate(meta.Currency, 3),
                            TotalNet = meta.NetAmount,
                            TotalVat = meta.VatAmount,
                            TotalGross = meta.GrossAmount,
                            KsefAcceptedAt = meta.AcquisitionDate.UtcDateTime, // data nadania numeru KSeF = data otrzymania
                            Xml = xml,
                            InvoiceHash = meta.InvoiceHash,
                            DownloadedAt = time.GetUtcNow().UtcDateTime
                        };
                        db.ReceivedInvoices.Add(received);
                        try
                        {
                            await db.SaveChangesAsync(ct); // każda faktura zapisana trwale - przerwanie niczego nie gubi
                            added.Add(received);
                            downloaded++;
                        }
                        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
                        {
                            // Równoległa synchronizacja (cykliczna i ręczna) zapisała tę fakturę wcześniej - jest już w bazie
                            DbErrors.Detach(db, received);
                        }
                        catch (DbUpdateException)
                        {
                            DbErrors.Detach(db, received); // inaczej końcowy zapis stanu synchronizacji też by się nie udał
                            throw;
                        }
                    }

                    checkpoint = meta.PermanentStorageDate;
                }

                if (budgetExhausted) break;

                if (!page.HasMore)
                {
                    // Pełne przejście do HWM: wszystko ≤ HWM jest pobrane i nic nowego już się tam nie pojawi
                    if (!page.IsTruncated && page.PermanentStorageHwmDate is { } hwm && (checkpoint is null || hwm > checkpoint))
                        checkpoint = hwm;
                    complete = true;
                    break;
                }
            }

            company.ReceivedInvoicesLastSyncError = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            company.ReceivedInvoicesLastSyncError = Truncate(ex.Message, 1000);
            logger.LogWarning(ex, "Synchronizacja faktur otrzymanych firmy {CompanyId} nie powiodła się", company.Id);
        }

        if (checkpoint is { } c && (company.ReceivedInvoicesSyncedUntil is null || c.UtcDateTime > company.ReceivedInvoicesSyncedUntil))
            company.ReceivedInvoicesSyncedUntil = c.UtcDateTime;

        await db.SaveChangesAsync(ct);

        // Powiadomienie o nowych fakturach - jego błąd nie może zepsuć synchronizacji (faktury są już zapisane)
        try
        {
            await notifier.NotifyAsync(company, added, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Nie udało się dodać powiadomienia o nowych fakturach firmy {CompanyId}", company.Id);
        }

        logger.LogInformation("Synchronizacja faktur otrzymanych firmy {CompanyId}: pobrano {Count}, kompletna: {Complete}", company.Id, downloaded, complete);
        return new SyncResultDto(downloaded, complete);
    }

    /// <summary>Termin płatności z XML faktury (do list i filtrów); faktura bez terminu lub nieczytelna - brak.</summary>
    private static DateOnly? ReadDueDate(string xml)
    {
        try
        {
            return FakturowanieKSeF.Ksef.Fa3.Fa3InvoiceReader.Read(xml).DueDate;
        }
        catch (Exception ex) when (ex is FormatException or System.Xml.XmlException)
        {
            return null;
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>
/// Cykliczna synchronizacja faktur otrzymanych wszystkich firm z tokenem KSeF. Interwał zgodnie z zaleceniem MF
/// (nie częściej niż co 15 minut); użytkownik może dodatkowo uruchomić synchronizację ręcznie (tryb mieszany).
/// </summary>
public sealed class ReceivedInvoicesWorker(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider time,
    ILogger<ReceivedInvoicesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Ksef:Receive:Enabled", true))
        {
            logger.LogInformation("Cykliczne pobieranie faktur otrzymanych jest wyłączone w konfiguracji.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Błąd cyklicznej synchronizacji faktur otrzymanych");
            }

            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken).ContinueWith(_ => { });
        }
    }

    /// <summary>
    /// Jeden cykl: synchronizacja wszystkich firm, którym minął odstęp. Każda firma w osobnym zakresie (własny kontekst
    /// bazy) i z własną obsługą błędów - błąd jednej firmy (np. nieczytelny token, błąd zapisu) nie pomija pozostałych
    /// (ISO-2, KSEF-6). Zwraca liczbę obsłużonych firm.
    /// </summary>
    public async Task<int> RunCycleAsync(CancellationToken ct = default)
    {
        var interval = TimeSpan.FromMinutes(Math.Max(15, configuration.GetValue("Ksef:Receive:IntervalMinutes", 15)));
        List<int> companyIds;
        using (var scope = scopes.CreateScope())
        {
            var due = time.GetUtcNow().UtcDateTime - interval;
            companyIds = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Companies
                .Where(c => c.KsefTokenEncrypted != null && (c.ReceivedInvoicesLastSyncAt == null || c.ReceivedInvoicesLastSyncAt < due))
                .OrderBy(c => c.Id)
                .Select(c => c.Id)
                .ToListAsync(ct);
        }

        foreach (var companyId in companyIds)
        {
            await RunForCompanyAsync(companyId, "faktur otrzymanych",
                (scope, company) => scope.ServiceProvider.GetRequiredService<ReceivedInvoiceSync>().SyncAsync(company, ct), ct);
            // Faktury sprzedażowe wystawione poza aplikacją (D44) - w tym samym cyklu, osobny punkt kontrolny
            if (configuration.GetValue("Ksef:ImportIssued:Enabled", true))
                await RunForCompanyAsync(companyId, "faktur wystawionych",
                    (scope, company) => scope.ServiceProvider.GetRequiredService<IssuedInvoiceImport>().SyncAsync(company, ct), ct);
        }
        return companyIds.Count;
    }

    private async Task RunForCompanyAsync(int companyId, string what, Func<IServiceScope, Company, Task> sync, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var company = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Companies.SingleOrDefaultAsync(c => c.Id == companyId, ct);
            if (company?.KsefTokenEncrypted is null) return;
            await sync(scope, company);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Synchronizacja {What} firmy {CompanyId} nie powiodła się - pozostałe firmy są obsługiwane dalej", what, companyId);
        }
    }
}
