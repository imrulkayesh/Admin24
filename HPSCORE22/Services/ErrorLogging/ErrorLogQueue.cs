// Services/ErrorLogging/ErrorLogQueue.cs
// In-memory queue between the code that logs (request threads) and ErrorLogWriter (background, writes the
// database). Logging therefore never waits for the database and never throws into the caller.
// Bounded: when the writer cannot keep up the oldest entries are dropped (counted), the app never runs out of memory.
// Flood guard: the same error (type + message + url) is stored at most MaxPerSignaturePer5Min times per 5 minutes.
using System.Collections.Concurrent;
using System.Threading.Channels;

namespace AlphaCare.Services.ErrorLogging
{
    public class ErrorLogQueue
    {
        private readonly Channel<ErrorLogEntry> _channel;
        private readonly ConcurrentDictionary<string, (DateTime WindowStart, int Count)> _seen = new();
        private readonly int _maxPerSignature;
        private long _dropped, _throttled;

        public ErrorLogQueue(ErrorLogOptions options)
        {
            _maxPerSignature = Math.Max(1, options.MaxPerSignaturePer5Min);
            _channel = Channel.CreateBounded<ErrorLogEntry>(new BoundedChannelOptions(Math.Max(100, options.QueueCapacity))
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true
            }, _ => Interlocked.Increment(ref _dropped));
        }

        public ChannelReader<ErrorLogEntry> Reader => _channel.Reader;
        public long Dropped => Interlocked.Read(ref _dropped);
        public long Throttled => Interlocked.Read(ref _throttled);

        // false = not queued (flood guard)
        public bool Enqueue(ErrorLogEntry entry)
        {
            string sig = entry.ExceptionType + "|" + entry.Message + "|" + entry.RequestUrl;
            if (sig.Length > 600) sig = sig[..600];
            var now = DateTime.UtcNow;
            var state = _seen.AddOrUpdate(sig, _ => (now, 1),
                (_, old) => now - old.WindowStart > TimeSpan.FromMinutes(5) ? (now, 1) : (old.WindowStart, old.Count + 1));
            if (state.Count > _maxPerSignature) { Interlocked.Increment(ref _throttled); return false; }

            if (_seen.Count > 5000)                                   // housekeeping of the flood guard
                foreach (var kv in _seen)
                    if (now - kv.Value.WindowStart > TimeSpan.FromMinutes(5)) _seen.TryRemove(kv.Key, out _);

            return _channel.Writer.TryWrite(entry);
        }
    }
}
