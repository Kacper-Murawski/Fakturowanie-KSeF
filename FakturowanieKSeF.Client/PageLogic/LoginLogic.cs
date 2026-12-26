using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using FakturowanieKSeF.Client;
using FakturowanieKSeF.Client.Components;
using FakturowanieKSeF.Client.Services;
using FakturowanieKSeF.Contracts;
using FakturowanieKSeF.Contracts.Calculation;
using FakturowanieKSeF.Contracts.Dtos;
using MudBlazor;

namespace FakturowanieKSeF.Client.PageLogic;

/// <summary>
/// Logika strony „Login” wspólna dla obu szat graficznych (D61): ładowanie i zapis danych, walidacja, wywołania API.
/// Widoki <c>Skins/Ksiegowa/Login.razor</c> i <c>Skins/Klasyczna/Login.razor</c> dziedziczą po tej klasie i różnią się tylko wyglądem.
/// </summary>
public abstract class LoginLogic : ComponentBase
{
    [Inject] protected AuthService Auth { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Inject] protected CompanyContext Ctx { get; set; } = default!;

    [SupplyParameterFromQuery] public string? ReturnUrl { get; set; }

    protected readonly LoginModel model = new();
    protected string? error;
    protected bool busy;
    protected bool twoFactor;
    protected bool useRecovery;
    protected string? code;
    protected bool emailNotConfirmed;
    protected bool resent;

    protected async Task ResendAsync()
    {
        busy = true;
        resent = await Auth.ResendConfirmationAsync(model.Email);
        busy = false;
    }

    protected async Task LoginAsync()
    {
        if (twoFactor && string.IsNullOrWhiteSpace(code))
        {
            error = "Podaj kod.";
            return;
        }

        busy = true;
        var result = await Auth.LoginAsync(model.Email, model.Password,
            twoFactor && !useRecovery ? code : null, twoFactor && useRecovery ? code : null);
        busy = false;
        error = result.Error;
        twoFactor = result.RequiresTwoFactor;
        emailNotConfirmed = result.EmailNotConfirmed;
        resent = false;

        if (result.Succeeded)
        {
            Ctx.Reset();
            // Tylko ścieżki wewnątrz aplikacji - ochrona przed przekierowaniem na obcą stronę (open redirect, SEC-2)
            Navigation.NavigateTo(FakturowanieKSeF.Contracts.Validation.ReturnUrl.Sanitize(ReturnUrl));
        }
    }

    protected sealed class LoginModel
    {
        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Podaj adres e-mail.")]
        [System.ComponentModel.DataAnnotations.EmailAddress(ErrorMessage = "Nieprawidłowy adres e-mail.")]
        public string Email { get; set; } = string.Empty;

        [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "Podaj hasło.")]
        public string Password { get; set; } = string.Empty;
    }
}
