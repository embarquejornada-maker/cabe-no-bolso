using System.Collections.Concurrent;

namespace CabeNoBolso;

public sealed class LoginThrottle
{
    public const int MaxFailuresPerEmail = 5;
    public const int MaxFailuresPerIp = 40;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, Bucket> _buckets = new();

    public LoginThrottle(TimeProvider clock)
    {
        _clock = clock;
    }

    public bool IsLocked(string key, int maxFailures)
    {
        if (!_buckets.TryGetValue(key, out var bucket))
            return false;

        lock (bucket)
        {
            ExpireIfNeeded(bucket);
            return bucket.Failures >= maxFailures;
        }
    }

    public void RegisterFailure(string key)
    {
        var bucket = _buckets.GetOrAdd(key, _ => new Bucket());
        lock (bucket)
        {
            ExpireIfNeeded(bucket);
            if (bucket.Failures == 0)
                bucket.WindowStart = _clock.GetUtcNow();
            bucket.Failures++;
        }
    }

    public void Reset(string key)
        => _buckets.TryRemove(key, out _);

    private void ExpireIfNeeded(Bucket bucket)
    {
        if (bucket.WindowStart != default && _clock.GetUtcNow() - bucket.WindowStart > Window)
        {
            bucket.Failures = 0;
            bucket.WindowStart = default;
        }
    }

    private sealed class Bucket
    {
        public int Failures;
        public DateTimeOffset WindowStart;
    }
}
