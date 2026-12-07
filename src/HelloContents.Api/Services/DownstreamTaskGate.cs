using HelloContents.Api.Options;
using Microsoft.Extensions.Options;

namespace HelloContents.Api.Services;

// Singleton：同一进程中的所有 HTTP 请求共享这些信号量。
public sealed class DownstreamTaskGate(IOptions<FetchOptions> options) : IDisposable
{
    private readonly Dictionary<string, SemaphoreSlim> _gates = options.Value.Resources.ToDictionary(x =>
    {
        return x.Key;
    }, x =>
    {
        return new SemaphoreSlim(x.Value.ConcurrencyLimit);
    });

    public async Task<T> RunAsync<T>(string resource, Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        var gate = _gates[resource];
        await gate.WaitAsync(cancellationToken); // 没有槽位时异步等待，不占用线程。
        try
        {
            return await operation();
        }
        finally
        {
            // 查询失败也必须归还槽位。
            gate.Release();
        }
    }

    public object Snapshot()
    {
        return _gates.ToDictionary(x =>
        {
            return x.Key;
        }, x =>
        {
            return new
            {
                limit = options.Value.Resources[x.Key].ConcurrencyLimit,
                active = options.Value.Resources[x.Key].ConcurrencyLimit - x.Value.CurrentCount
            };
        });
    }

    public void Dispose()
    {
        foreach (var gate in _gates.Values)
        {
            gate.Dispose();
        }
    }
}
