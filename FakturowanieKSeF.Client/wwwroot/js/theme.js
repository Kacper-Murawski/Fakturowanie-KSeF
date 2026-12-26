// Szata graficzna (D61) i tryb jasny/ciemny (D50), ustawiane przed pierwszym rysowaniem strony (bez mignięcia).
// Szata: "ksiegowa" (domyślna, MudBlazor) albo "klasyczna" (pierwotny wygląd na Bootstrapie). Arkusze stylów
// oznaczone data-skin-only są włączane tylko w swojej szacie - MudBlazor ma globalny reset stylów, który zepsułby
// wygląd klasyczny. Wybór użytkownika w localStorage; bez wyboru trybu - ustawienie systemu.
// Plik lokalny - zgodny z CSP (script-src 'self'); wczytywany w <head> PO arkuszach stylów.
(function () {
    var themeKey = 'ksef.theme';
    var skinKey = 'ksef.skin';
    var colors = {
        ksiegowa: { light: '#1d2733', dark: '#1a2332' },
        klasyczna: { light: '#047857', dark: '#0b1114' }
    };

    function stored(key) {
        try { return localStorage.getItem(key); } catch (e) { return null; }
    }

    var skin = stored(skinKey) === 'klasyczna' ? 'klasyczna' : 'ksiegowa';
    document.documentElement.setAttribute('data-skin', skin);
    var links = document.querySelectorAll('link[data-skin-only]');
    for (var i = 0; i < links.length; i++)
        links[i].disabled = links[i].getAttribute('data-skin-only') !== skin;

    function apply(theme) {
        document.documentElement.setAttribute('data-bs-theme', theme);
        var meta = document.querySelector('meta[name=theme-color]');
        if (meta) meta.setAttribute('content', colors[skin][theme]);
    }

    var initial = stored(themeKey);
    if (initial !== 'light' && initial !== 'dark')
        initial = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
    apply(initial);

    window.ksefTheme = {
        get: function () { return document.documentElement.getAttribute('data-bs-theme') || 'light'; },
        toggle: function () {
            var next = window.ksefTheme.get() === 'dark' ? 'light' : 'dark';
            apply(next);
            try { localStorage.setItem(themeKey, next); } catch (e) { }
            return next;
        }
    };

    // Zmiana szaty przeładowuje stronę: obie szaty mają inne arkusze stylów i inny układ
    window.ksefSkin = {
        get: function () { return skin; },
        set: function (value) {
            try { localStorage.setItem(skinKey, value === 'klasyczna' ? 'klasyczna' : 'ksiegowa'); } catch (e) { }
            location.reload();
        }
    };
})();
