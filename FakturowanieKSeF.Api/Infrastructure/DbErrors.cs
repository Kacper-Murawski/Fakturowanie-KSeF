using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FakturowanieKSeF.Api.Infrastructure;

/// <summary>Rozpoznawanie błędów zapisu w usługach w tle (izolacja błędów - ISO-2, KSEF-6).</summary>
public static class DbErrors
{
    /// <summary>Naruszenie unikalnego indeksu (np. faktura pobrana równolegle przez inną synchronizację).</summary>
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    /// <summary>
    /// Odłącza encję, której zapis się nie powiódł - inaczej kolejny <c>SaveChanges</c> w tym samym kontekście próbowałby
    /// zapisać ją ponownie i też kończyłby się błędem (zapis stanu synchronizacji, kolejnej faktury itd.).
    /// </summary>
    public static void Detach(DbContext db, object entity)
    {
        var entry = db.Entry(entity);
        foreach (var navigation in entry.Collections)
            if (navigation.CurrentValue is System.Collections.IEnumerable children)
                foreach (var child in children.Cast<object>().ToList())
                    db.Entry(child).State = EntityState.Detached;
        entry.State = EntityState.Detached;
    }

    /// <summary>
    /// Odrzuca niezapisane zmiany kontekstu po nieudanym zapisie: nowe encje są odłączane, zmienione - przywracane
    /// ze stanu w bazie. Kontekst nadaje się do dalszej pracy (kolejna wysyłka, kolejna firma) - jeden błąd nie przerywa
    /// całego przebiegu usługi w tle (ISO-2).
    /// </summary>
    public static async Task DiscardChangesAsync(DbContext db, CancellationToken ct = default)
    {
        foreach (var entry in db.ChangeTracker.Entries().Where(e => e.State != EntityState.Unchanged && e.State != EntityState.Detached).ToList())
        {
            if (entry.State == EntityState.Added) entry.State = EntityState.Detached;
            else await entry.ReloadAsync(ct);
        }
    }
}
