using System.ComponentModel.DataAnnotations;

namespace PaymentsApi.Contracts;

public sealed record PaymentRequest(
    [Required] string? AccountId,
    [Range(1, long.MaxValue, ErrorMessage = "AmountMinor must be positive.")] long AmountMinor,
    [Required, RegularExpression("^[A-Z]{3}$", ErrorMessage = "Currency must be a three-letter code.")] string? Currency);
