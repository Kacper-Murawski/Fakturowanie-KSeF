using Microsoft.JSInterop;

namespace FakturowanieKSeF.Client.Services;

/// <summary>Szata graficzna aplikacji (D61).</summary>
public enum Skin
{
    /// <summary>Domyślna: układ „programu księgowego” na komponentach MudBlazor.</summary>
    Ksiegowa,

    /// <summary>Pierwotny wygląd na Bootstrapie i design systemie D50.</summary>
    Klasyczna
}

/// <summary>
/// Wybrana szata graficzna (D61). Wybór zapisuje i stosuje <c>js/theme.js</c> przed pierwszym rysowaniem strony
/// (atrybut <c>data-skin</c>, włączenie arkuszy stylów danej szaty, localStorage). Odczyt jest synchroniczny
/// (Blazor WebAssembly), więc już pierwsze rysowanie wybiera właściwy układ i widoki stron.
/// Zmiana szaty przeładowuje stronę - szaty mają inne arkusze stylów.
/// </summary>
public sealed class SkinState(IJSRuntime js)
{
    private Skin? current;

    public Skin Current => current ??= Read();

    public bool IsKsiegowa => Current == Skin.Ksiegowa;

    public static string Name(Skin skin) => skin == Skin.Klasyczna ? "Klasyczna" : "Księgowa";

    public async Task SetAsync(Skin skin)
    {
        if (skin == Current) return;
        try
        {
            await js.InvokeVoidAsync("ksefSkin.set", skin == Skin.Klasyczna ? "klasyczna" : "ksiegowa");
        }
        catch (JSException)
        {
            // Bez js/theme.js (stara wersja strony w pamięci podręcznej) zostaje bieżąca szata
        }
    }

    private Skin Read()
    {
        try
        {
            if (js is IJSInProcessRuntime inProcess)
                return inProcess.Invoke<string>("ksefSkin.get") == "klasyczna" ? Skin.Klasyczna : Skin.Ksiegowa;
        }
        catch (JSException)
        {
        }
        return Skin.Ksiegowa;
    }
}
