using AtomSSH.Core.Results;
namespace AtomSSH.Core.Hosts;

public interface IKnownHostCatalog
{
    Task<OperationResult<List<KnownHostEntry>>> ListAsync(CancellationToken token);
    Task<OperationResult> ForgetAsync(KnownHostEntry expected, CancellationToken token);
}
