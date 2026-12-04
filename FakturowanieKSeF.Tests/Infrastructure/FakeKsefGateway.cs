using FakturowanieKSeF.Ksef;

namespace FakturowanieKSeF.Tests.Infrastructure;

/// <summary>
/// Atrapa KSeF do testów automatycznych (bez sieci). Pozwala zasymulować przyjęcie, odrzucenie, przetwarzanie
/// i awarie komunikacji. Rejestruje wywołania, żeby testy mogły sprawdzić, co zostało wysłane.
/// </summary>
public sealed class FakeKsefGateway : IKsefGateway
{
    public const string ValidToken = "token-testowy-poprawny";

    /// <summary>Zegar atrapy - ten sam co aplikacji (daty przyjęcia faktur w KSeF).</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    private int _counter;

    /// <summary>Kolejne odpowiedzi na odpytanie o status (gdy pusta - faktura przyjęta).</summary>
    public Queue<KsefInvoiceStatus> StatusResponses { get; } = new();

    /// <summary>Wyjątek rzucany przy wysyłce (symulacja awarii sieci).</summary>
    public Exception? SendFailure { get; set; }

    /// <summary>Wyjątek rzucany przy odpytaniu o status.</summary>
    public Exception? StatusFailure { get; set; }

    public bool UpoReady { get; set; } = true;

    public List<(string Nip, byte[] Xml)> SentInvoices { get; } = [];

    /// <summary>Faktury „wystawione przez innych” na dany NIP nabywcy: metadane + XML.</summary>
    public Dictionary<string, List<(KsefInvoiceMetadata Meta, string Xml)>> Received { get; } = [];

    /// <summary>HWM zwracany przez KSeF (null - brak).</summary>
    public DateTimeOffset? Hwm { get; set; }

    public Exception? DownloadFailure { get; set; }

    /// <summary>Wywoływane przy pobraniu faktury - np. symulacja równoległej synchronizacji zapisującej tę samą fakturę.</summary>
    public Action<string, string>? OnDownload { get; set; }

    public List<(string Nip, DateTimeOffset From, int Page)> Queries { get; } = [];
    public int Downloads { get; private set; }
    public List<string> ClosedSessions { get; } = [];

    public Task VerifyTokenAsync(string nip, string ksefToken, CancellationToken ct = default) =>
        ksefToken == ValidToken
            ? Task.CompletedTask
            : throw new KsefAuthenticationException("KSeF odrzucił token (sprawdź, czy token jest aktywny i wystawiony dla tego NIP).");

    public Task<string> GenerateTestTokenAsync(string nip, CancellationToken ct = default) => Task.FromResult(ValidToken);

    /// <summary>Błąd po otwarciu sesji, ZANIM dokument dotarł do KSeF (faktury nie ma w sesji).</summary>
    public Exception? FailAfterSessionOpened { get; set; }

    /// <summary>Błąd PO przyjęciu dokumentu przez KSeF - odpowiedź nie dociera do aplikacji (KSEF-1).</summary>
    public Exception? FailAfterAccept { get; set; }

    /// <summary>Odpytanie o status zwraca „w toku” bez końca.</summary>
    public bool ProcessingForever { get; set; }

    /// <summary>
    /// Ponowna wysyłka dokumentu już przyjętego daje status 440 „Duplikat faktury”. Domyślnie wyłączone - testy
    /// wysyłają identyczne faktury różnych firm o tym samym NIP.
    /// </summary>
    public bool DetectDuplicates { get; set; }

    /// <summary>Faktury w sesjach: numer sesji → (numer referencyjny faktury, skrót dokumentu).</summary>
    public Dictionary<string, List<(string Reference, string Hash)>> Sessions { get; } = [];

    private readonly HashSet<string> _acceptedHashes = [];
    private readonly HashSet<string> _duplicates = [];

    public Task<KsefSendResult> SendInvoiceAsync(string nip, string ksefToken, byte[] invoiceXml, Func<string, Task>? sessionOpened = null,
        CancellationToken ct = default) => SendCoreAsync(nip, ksefToken, invoiceXml, sessionOpened);

    private async Task<KsefSendResult> SendCoreAsync(string nip, string ksefToken, byte[] invoiceXml, Func<string, Task>? sessionOpened)
    {
        if (ksefToken != ValidToken) throw new KsefAuthenticationException("Nieprawidłowy token.");
        if (SendFailure is not null) throw SendFailure;

        var n = Interlocked.Increment(ref _counter);
        var session = $"SESJA-{n}";
        lock (Sessions) Sessions[session] = [];
        if (sessionOpened is not null) await sessionOpened(session);
        if (FailAfterSessionOpened is { } beforeSend) throw beforeSend;

        SentInvoices.Add((nip, invoiceXml));
        var reference = $"FAKTURA-{n}";
        var hash = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(invoiceXml));
        lock (Sessions)
        {
            Sessions[session].Add((reference, hash));
            // Ten sam dokument przyjęty już wcześniej - KSeF zgłosi duplikat (440)
            if (!_acceptedHashes.Add(hash) && DetectDuplicates) _duplicates.Add(reference);
        }
        if (FailAfterAccept is { } lost) throw lost;
        return new KsefSendResult(session, reference);
    }

    public Task<string?> FindSessionInvoiceAsync(string nip, string ksefToken, string sessionReferenceNumber, string invoiceHash,
        CancellationToken ct = default)
    {
        lock (Sessions)
            return Task.FromResult(Sessions.TryGetValue(sessionReferenceNumber, out var list)
                ? list.Where(x => x.Hash == invoiceHash).Select(x => (string?)x.Reference).FirstOrDefault()
                : null);
    }

    public Task<KsefInvoiceStatus> GetInvoiceStatusAsync(string nip, string ksefToken, string sessionReferenceNumber,
        string invoiceReferenceNumber, CancellationToken ct = default)
    {
        if (StatusFailure is not null) throw StatusFailure;
        lock (Sessions)
            if (_duplicates.Contains(invoiceReferenceNumber))
                return Task.FromResult(new KsefInvoiceStatus(440, "Duplikat faktury", [], null, null));
        if (ProcessingForever) return Task.FromResult(new KsefInvoiceStatus(150, "Trwa przetwarzanie", [], null, null));

        return Task.FromResult(StatusResponses.Count > 0
            ? StatusResponses.Dequeue()
            : new KsefInvoiceStatus(200, "Sukces", [], KsefNumber(nip, invoiceReferenceNumber), Clock.GetUtcNow()));
    }

    public Task CloseSessionAsync(string nip, string ksefToken, string sessionReferenceNumber, CancellationToken ct = default)
    {
        ClosedSessions.Add(sessionReferenceNumber);
        return Task.CompletedTask;
    }

    public Task<KsefMetadataPage> QueryReceivedInvoicesAsync(string nip, string ksefToken, DateTimeOffset from, int pageOffset,
        int pageSize, CancellationToken ct = default)
    {
        lock (Queries) Queries.Add((nip, from, pageOffset));
        var all = (Received.TryGetValue(nip, out var list) ? list : [])
            .Where(x => x.Meta.PermanentStorageDate >= from && (Hwm is null || x.Meta.PermanentStorageDate <= Hwm))
            .OrderBy(x => x.Meta.PermanentStorageDate)
            .Select(x => x.Meta)
            .ToList();
        var page = all.Skip(pageOffset * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new KsefMetadataPage(page, all.Count > (pageOffset + 1) * pageSize, false, Hwm));
    }

    /// <summary>Faktury wystawione przez firmę (NIP sprzedawcy) - np. w innym programie (D44).</summary>
    public Dictionary<string, List<(KsefInvoiceMetadata Meta, string Xml)>> Issued { get; } = [];

    public Task<KsefMetadataPage> QueryIssuedInvoicesAsync(string nip, string ksefToken, DateTimeOffset from, int pageOffset,
        int pageSize, CancellationToken ct = default)
    {
        lock (Queries) Queries.Add((nip, from, pageOffset));
        var all = (Issued.TryGetValue(nip, out var list) ? list : [])
            .Where(x => x.Meta.PermanentStorageDate >= from && (Hwm is null || x.Meta.PermanentStorageDate <= Hwm))
            .OrderBy(x => x.Meta.PermanentStorageDate)
            .Select(x => x.Meta)
            .ToList();
        var page = all.Skip(pageOffset * pageSize).Take(pageSize).ToList();
        return Task.FromResult(new KsefMetadataPage(page, all.Count > (pageOffset + 1) * pageSize, false, Hwm));
    }

    public Task<string> DownloadInvoiceAsync(string nip, string ksefToken, string ksefNumber, CancellationToken ct = default)
    {
        if (DownloadFailure is not null) throw DownloadFailure;
        Downloads++;
        OnDownload?.Invoke(nip, ksefNumber);
        var source = Received.TryGetValue(nip, out var received) && received.Any(x => x.Meta.KsefNumber == ksefNumber)
            ? received
            : Issued[nip];
        return Task.FromResult(source.Single(x => x.Meta.KsefNumber == ksefNumber).Xml);
    }

    public Task<string?> GetUpoAsync(string nip, string ksefToken, string sessionReferenceNumber, string ksefNumber,
        CancellationToken ct = default) =>
        Task.FromResult(UpoReady ? $"<Potwierdzenie><NumerKSeFDokumentu>{ksefNumber}</NumerKSeFDokumentu></Potwierdzenie>" : null);

    /// <summary>Numer KSeF w formacie zgodnym z typem TNumerKSeF (NIP-RRRRMMDD-12 znaków hex-2 znaki hex).</summary>
    public static string KsefNumber(string nip, string invoiceReferenceNumber) =>
        $"{nip}-20261101-{int.Parse(invoiceReferenceNumber["FAKTURA-".Length..]):X12}-00";
}
