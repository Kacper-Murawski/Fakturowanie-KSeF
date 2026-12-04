namespace FakturowanieKSeF.Tests.Infrastructure;

/// <summary>
/// Zegar testowy (TST-1, TST-2): aplikacja w testach używa tej samej, zatrzymanej chwili co dane testowe, więc wynik
/// testów nie zależy od dnia uruchomienia. Domyślnie 10.11.2026 12:00 czasu polskiego - daty w danych testowych
/// (faktury z listopada 2026, zrzuty ekranu do pracy) są względem niej „bieżące”. Upływ czasu: <see cref="Advance"/>.
/// </summary>
public sealed class TestClock : TimeProvider
{
    /// <summary>Chwila startowa zegara testowego: 10.11.2026 12:00 czasu polskiego (11:00 UTC).</summary>
    public static readonly DateTimeOffset Start = new(2026, 11, 10, 11, 0, 0, TimeSpan.Zero);

    private readonly Lock _lock = new();
    private DateTimeOffset _now;

    public TestClock(DateTimeOffset? start = null) => _now = start ?? Start;

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock) return _now;
    }

    /// <summary>Upływ czasu (np. 8 dni do kolejnego przypomnienia) zamiast przestawiania dat w bazie.</summary>
    public void Advance(TimeSpan by)
    {
        lock (_lock) _now += by;
    }

    public void Set(DateTimeOffset now)
    {
        lock (_lock) _now = now;
    }

    /// <summary>Bieżąca chwila jako <see cref="DateTime"/> UTC - tak jak zapisuje ją aplikacja.</summary>
    public DateTime UtcDateTime => GetUtcNow().UtcDateTime;

    /// <summary>Dzisiejsza data czasu polskiego - ta sama, którą liczy serwer (<c>PolishDate.Today</c>).</summary>
    public DateOnly Today => FakturowanieKSeF.Api.Infrastructure.PolishDate.Today(this);
}
