using MudBlazor;

namespace FakturowanieKSeF.Client;

/// <summary>
/// Motyw interfejsu (D60): Material Design z biblioteki MudBlazor, kolor przewodni granatowy,
/// małe zaokrąglenia i gęstsze tabele - wygląd typowego programu biurowego.
/// </summary>
public static class AppTheme
{
    public static readonly MudTheme Theme = new()
    {
        PaletteLight = new PaletteLight
        {
            Primary = "#1d4f91",
            PrimaryDarken = "#163d70",
            Secondary = "#546e7a",
            Tertiary = "#00796b",
            Info = "#0277bd",
            Success = "#2e7d32",
            Warning = "#ed6c02",
            Error = "#c62828",
            AppbarBackground = "#1d4f91",
            AppbarText = "#ffffff",
            Background = "#f4f5f7",
            Surface = "#ffffff",
            DrawerBackground = "#ffffff",
            DrawerText = "rgba(0,0,0,0.80)",
            DrawerIcon = "rgba(0,0,0,0.60)",
            TextPrimary = "rgba(0,0,0,0.87)",
            TextSecondary = "rgba(0,0,0,0.60)",
            LinesDefault = "rgba(0,0,0,0.12)",
            TableLines = "rgba(0,0,0,0.10)",
            TableHover = "rgba(29,79,145,0.05)"
        },
        PaletteDark = new PaletteDark
        {
            Primary = "#7aa7e6",
            Secondary = "#90a4ae",
            Tertiary = "#4db6ac",
            Info = "#4fc3f7",
            Success = "#66bb6a",
            Warning = "#ffa726",
            Error = "#ef5350",
            AppbarBackground = "#1a2332",
            AppbarText = "#e6edf0",
            Background = "#121820",
            Surface = "#1b232e",
            DrawerBackground = "#161d27",
            DrawerText = "rgba(230,237,240,0.85)",
            DrawerIcon = "rgba(230,237,240,0.65)",
            TextPrimary = "#e6edf0",
            TextSecondary = "rgba(230,237,240,0.65)",
            LinesDefault = "rgba(255,255,255,0.12)",
            TableLines = "rgba(255,255,255,0.10)",
            TableStriped = "rgba(255,255,255,0.025)",
            TableHover = "rgba(255,255,255,0.05)"
        },
        LayoutProperties = new LayoutProperties
        {
            DefaultBorderRadius = "4px",
            DrawerWidthLeft = "248px",
            AppbarHeight = "56px"
        },
        Typography = new Typography
        {
            Default = new DefaultTypography
            {
                FontFamily = ["Roboto", "system-ui", "Segoe UI", "Arial", "sans-serif"],
                FontSize = ".875rem",
                LineHeight = "1.43"
            },
            H4 = new H4Typography { FontSize = "1.6rem", FontWeight = "400", LineHeight = "1.3" },
            H6 = new H6Typography { FontSize = "1.05rem", FontWeight = "500", LineHeight = "1.4" },
            Button = new ButtonTypography { TextTransform = "none", FontWeight = "500" }
        }
    };
}
