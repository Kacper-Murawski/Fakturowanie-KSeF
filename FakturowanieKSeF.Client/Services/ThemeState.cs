using Microsoft.JSInterop;

namespace FakturowanieKSeF.Client.Services;

/// <summary>
/// Tryb jasny/ciemny (D50, D60): jeden stan dla motywu MudBlazor (<c>MudThemeProvider</c>) i dla stron jeszcze
/// w Bootstrapie (atrybut <c>data-bs-theme</c> ustawiany przez <c>js/theme.js</c>, wybór zapamiętany w localStorage).
/// </summary>
public sealed class ThemeState(IJSRuntime js)
{
    public bool IsDark { get; private set; }

    public event Action? Changed;

    /// <summary>Odczyt motywu ustawionego przez js/theme.js przed pierwszym rysowaniem strony.</summary>
    public async Task LoadAsync()
    {
        try
        {
            Set(await js.InvokeAsync<string>("ksefTheme.get") == "dark");
        }
        catch (JSException)
        {
            // Bez js/theme.js (np. stara wersja strony w pamięci podręcznej) zostaje tryb jasny
        }
    }

    public async Task ToggleAsync()
    {
        try
        {
            Set(await js.InvokeAsync<string>("ksefTheme.toggle") == "dark");
        }
        catch (JSException)
        {
            Set(!IsDark);
        }
    }

    private void Set(bool dark)
    {
        if (dark == IsDark) return;
        IsDark = dark;
        Changed?.Invoke();
    }
}
