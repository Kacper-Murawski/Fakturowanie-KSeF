using System.ComponentModel.DataAnnotations;

namespace FakturowanieKSeF.Contracts.Dtos;

/// <summary>Stan integracji firmy z KSeF. Sam token nigdy nie jest zwracany do przeglądarki.</summary>
public sealed record KsefSettingsDto(bool HasToken, DateTime? TokenUpdatedAt, string Environment);

public sealed class SaveKsefTokenRequest
{
    [Required(ErrorMessage = "Wklej token KSeF.")]
    [MaxLength(1000)]
    public string Token { get; set; } = string.Empty;
}

/// <summary>Ostatnia próba wysyłki faktury do KSeF.</summary>
public sealed record KsefSubmissionDto(
    DateTime SentAt,
    int? StatusCode,
    string? StatusDescription,
    IReadOnlyList<string> StatusDetails,
    string? KsefNumber,
    DateTime? KsefAssignedAt,
    bool HasUpo,
    DateTime? CompletedAt,
    int FailedAttempts,
    string? LastError,
    // „Wymaga wyjaśnienia” - faktura mogła trafić do KSeF, ale nie ma statusu końcowego (D58)
    bool NeedsAttention = false,
    // Czy aplikacja sama jeszcze sprawdza KSeF (status, UPO); false - tylko ręcznie („Sprawdź ponownie”, „Pobierz UPO”)
    bool AutoChecking = false);
