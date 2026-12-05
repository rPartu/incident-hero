using System.ComponentModel.DataAnnotations;

namespace LedgerApi.Contracts;

public sealed record EntryRequest(
    [Required] string? IdempotencyKey,
    [Required] string? AccountId,
    [Range(1, long.MaxValue, ErrorMessage = "AmountMinor must be positive.")] long AmountMinor,
    [Required, RegularExpression("^[A-Z]{3}$")] string? Currency);
