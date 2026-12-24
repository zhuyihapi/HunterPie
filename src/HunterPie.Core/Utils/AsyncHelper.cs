using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace HunterPie.Core.Utils;

public static class AsyncHelper
{
    public static List<T> Collect<T>(this IAsyncEnumerable<T> self)
    {
        return self.ToBlockingEnumerable()
            .ToList();
    }

    public static IEnumerable<T> AwaitResults<T>(this IEnumerable<Task<T>> source) =>
        source.Select(it => it.Result);

    public static async IAsyncEnumerable<T> ToAsyncEnumerable<T>(this IEnumerable<Task<T>> source)
    {
        foreach (Task<T> element in source)
            yield return await element;
    }
}