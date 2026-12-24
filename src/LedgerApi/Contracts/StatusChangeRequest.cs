using System.ComponentModel.DataAnnotations;
using LedgerApi.Data;

namespace LedgerApi.Contracts;

public sealed record StatusChangeRequest([Required] EntryStatus? Status);
