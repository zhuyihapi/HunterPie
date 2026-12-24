using HunterPie.Integrations.Poogie.Common.Models;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Poogie.Common;

internal interface IPoogieClientAsync
{
    public Task<PoogieResult<T>> GetAsync<T>(string path);
}
