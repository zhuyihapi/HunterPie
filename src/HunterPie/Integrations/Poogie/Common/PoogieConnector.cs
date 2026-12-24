using HunterPie.Integrations.Poogie.Common.Models;
using System.Threading.Tasks;

namespace HunterPie.Integrations.Poogie.Common;

// Patch notes and notifications still expect an unavailable backend in offline builds.
internal class PoogieConnector : IPoogieClientAsync
{
    public Task<PoogieResult<T>> GetAsync<T>(string path) =>
        Task.FromResult(new PoogieResult<T>(default, PoogieError.Default()));
}
