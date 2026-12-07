using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace HelloContents.Api.RateLimiting;

public interface IFrequencyStore
{
    Task<long> IncrementAsync(string key, TimeSpan window);
}

// 单进程教学模式；不同应用实例之间不共享计数。
public sealed class MemoryFrequencyStore(TimeProvider clock) : IFrequencyStore
{
    private readonly ConcurrentDictionary<string, Queue<long>> _windows = new();

    public Task<long> IncrementAsync(string key, TimeSpan window)
    {
        var queue = _windows.GetOrAdd(key, _ =>
        {
            return new();
        });
        lock (queue)
        {
            var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
            while (queue.TryPeek(out var time) && time <= now - window.TotalMilliseconds)
            {
                queue.Dequeue();
            }

            queue.Enqueue(now);
            return Task.FromResult((long)queue.Count);
        }
    }
}

// Sorted Set + Lua：清理、计数、写入作为一次原子操作执行。
public sealed class RedisFrequencyStore : IFrequencyStore, IDisposable
{
    private readonly Lazy<Task<ConnectionMultiplexer>> _connection;
    private const string Script = """
        local t = redis.call('TIME')
        local now = t[1] * 1000 + math.floor(t[2] / 1000)
        redis.call('ZREMRANGEBYSCORE', KEYS[1], '-inf', now - tonumber(ARGV[1]))
        redis.call('ZADD', KEYS[1], now, ARGV[2])
        redis.call('PEXPIRE', KEYS[1], ARGV[1])
        return redis.call('ZCARD', KEYS[1])
        """;

    public RedisFrequencyStore(IOptions<Options.FrequencyOptions> options)
    {
        _connection = new(() =>
        {
            return ConnectionMultiplexer.ConnectAsync(options.Value.RedisConnection);
        });
    }

    public async Task<long> IncrementAsync(string key, TimeSpan window)
    {
        var connection = await _connection.Value;
        return (long)await connection.GetDatabase().ScriptEvaluateAsync(Script, [(RedisKey)$"hello-contents:{key}"], [(long)window.TotalMilliseconds, Guid.NewGuid().ToString("N")]);
    }

    public void Dispose()
    {
        if (_connection.IsValueCreated && _connection.Value.IsCompletedSuccessfully)
        {
            _connection.Value.Result.Dispose();
        }
    }
}
