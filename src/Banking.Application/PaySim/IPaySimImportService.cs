namespace Banking.Application.PaySim;

public interface IPaySimImportService
{
    Task<PaySimImportBatchResult> RunImportAsync(
        PaySimImportCommand command,
        CancellationToken cancellationToken = default);
}
