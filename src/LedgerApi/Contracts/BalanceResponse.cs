namespace LedgerApi.Contracts;

public sealed record BalanceResponse(string AccountId, IReadOnlyDictionary<string, long> Balances);
