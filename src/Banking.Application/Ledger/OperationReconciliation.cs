namespace Banking.Application.Ledger;

public sealed record LedgerOperationDiscrepancy(string OperationType, Guid OperationId, string Code);

// Pure comparison rules; simulated internal records are the supported comparison data.
public static class OperationReconciliation
{
    public sealed record Transfer(Guid Id, Guid Source, Guid Destination, decimal Amount, string Status);
    public sealed record Entry(Guid Id, string Type, Guid OperationId);
    public sealed record Posting(Guid JournalId, Guid? BankingAccountId, string Direction, long Amount, string Currency);
    public sealed record Statement(Guid OperationId, string Type, Guid AccountId, string Direction, decimal Amount);

    public static IReadOnlyCollection<LedgerOperationDiscrepancy> Compare(IEnumerable<Transfer> transfers,
        IEnumerable<Entry> entries, IEnumerable<Posting> postings, IEnumerable<Statement> statements)
    {
        var transferRows = transfers.ToArray();
        var entryRows = entries.ToArray();
        var statementRows = statements.ToArray();
        var entriesByOperation = entryRows.ToLookup(x => (x.Type, x.OperationId));
        var postingsByEntry = postings.ToLookup(x => x.JournalId);
        var statementsByOperation = statementRows.ToLookup(x => (x.Type, x.OperationId));
        var discrepancies = new List<LedgerOperationDiscrepancy>();

        foreach (var group in transferRows.GroupBy(x => x.Id))
        {
            var transfer = group.First();
            var journals = entriesByOperation[("Transfer", transfer.Id)].ToArray();
            if (group.Count() != 1) Add("Transfer", transfer.Id, "duplicate_transfer");
            if (journals.Length != 1) Add("Transfer", transfer.Id, journals.Length == 0 ? "missing_journal" : "duplicate_journal");
            else
            {
                var rows = postingsByEntry[journals[0].Id].ToArray();
                if (rows.Length != 2 || !Matches(rows, transfer.Source, "Debit", transfer.Amount)
                    || !Matches(rows, transfer.Destination, "Credit", transfer.Amount))
                    Add("Transfer", transfer.Id, "journal_amount_or_account_mismatch");
            }
            var history = statementsByOperation[("Transfer", transfer.Id)].ToArray();
            if (history.Length != 2 || !history.Any(x => x.AccountId == transfer.Source && x.Direction == "Debit" && x.Amount == transfer.Amount)
                || !history.Any(x => x.AccountId == transfer.Destination && x.Direction == "Credit" && x.Amount == transfer.Amount))
                Add("Transfer", transfer.Id, "statement_missing_duplicate_or_mismatched");
            if (transfer.Status != "Completed") Add("Transfer", transfer.Id, "unsupported_status");
        }
        var transferIds = transferRows.Select(x => x.Id).ToHashSet();
        foreach (var id in entryRows.Where(x => x.Type == "Transfer").Select(x => x.OperationId)
            .Concat(statementRows.Where(x => x.Type == "Transfer").Select(x => x.OperationId)).Distinct().Where(id => !transferIds.Contains(id)))
            Add("Transfer", id, "missing_transfer");

        var deposits = statementRows.Where(x => x.Type == "Deposit").ToLookup(x => x.OperationId);
        foreach (var id in deposits.Select(x => x.Key).Union(entryRows.Where(x => x.Type == "Deposit").Select(x => x.OperationId)))
        {
            var history = deposits[id].ToArray();
            var journals = entriesByOperation[("Deposit", id)].ToArray();
            if (history.Length != 1) Add("Deposit", id, history.Length == 0 ? "missing_statement" : "duplicate_statement");
            if (journals.Length != 1) Add("Deposit", id, journals.Length == 0 ? "missing_journal" : "duplicate_journal");
            if (history.Length == 1 && journals.Length == 1)
            {
                var rows = postingsByEntry[journals[0].Id].ToArray();
                if (history[0].Direction != "Credit" || rows.Length != 2
                    || !Matches(rows, history[0].AccountId, "Credit", history[0].Amount)
                    || !Matches(rows, null, "Debit", history[0].Amount))
                    Add("Deposit", id, "journal_amount_or_account_mismatch");
            }
        }
        return discrepancies.OrderBy(x => x.OperationType).ThenBy(x => x.OperationId).ThenBy(x => x.Code).ToArray();

        void Add(string type, Guid id, string code) => discrepancies.Add(new(type, id, code));
        static bool Matches(Posting[] rows, Guid? account, string direction, decimal amount) => amount > 0
            && rows.Any(x => x.BankingAccountId == account && x.Direction == direction && x.Amount / 100m == amount && x.Currency == "USD");
    }
}
