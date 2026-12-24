using HunterPie.Core.Scan.Service;
using System.Threading;
using System.Threading.Tasks;

namespace HunterPie.Features.Scan.Service;

internal interface IControllableScanService : IScanService
{
    Task DrainAsync();
    public void Start(CancellationToken cancellationToken);
}