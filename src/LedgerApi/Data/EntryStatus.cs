namespace LedgerApi.Data;

// Where an entry is in its payment's life. Only Completed entries count toward a balance; an entry
// moves only Pending -> Completed or Pending -> Voiding -> Voided.
public enum EntryStatus
{
    Pending,
    Completed,
    Voiding,
    Voided,
}
