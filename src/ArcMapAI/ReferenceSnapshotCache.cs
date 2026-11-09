using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace ArcMapAI
{
    // Short-lived cache for READ-ONLY typed reference snapshots. A cache hit
    // avoids reopening the MXD and re-running native ArcObjects persistence.
    // The signature includes size and UTC write ticks, so an edited reference
    // file is never silently served from a stale snapshot.
    internal sealed class ReferenceSnapshotCacheEntry
    {
        public string Key { get; set; }
        public long SizeBytes { get; set; }
        public long LastWriteUtcTicks { get; set; }
        public DateTime ExpiresUtc { get; set; }
        public ReferenceStyleSnapshot Snapshot { get; set; }
        public int Hits { get; set; }
    }

    internal static class ReferenceSnapshotCache
    {
        internal const int MaximumEntries = 4;
        internal static readonly TimeSpan TimeToLive = TimeSpan.FromMinutes(5);

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, ReferenceSnapshotCacheEntry> Entries =
            new Dictionary<string, ReferenceSnapshotCacheEntry>(StringComparer.OrdinalIgnoreCase);
        private static long _hits;
        private static long _misses;
        private static long _invalidated;
        private static long _evicted;

        public static ReferenceStyleSnapshot GetOrCreate(string path,
            Func<ReferenceStyleSnapshot> factory, out bool cacheHit)
        {
            if (factory == null)
                throw new ArgumentException("参考快照工厂不能为空。");
            FileInfo info = new FileInfo(path);
            if (!info.Exists)
                throw new FileNotFoundException("参考 MXD 不存在", path);
            string key = info.FullName;
            long size = info.Length;
            long ticks = info.LastWriteTimeUtc.Ticks;
            DateTime now = DateTime.UtcNow;
            cacheHit = false;
            lock (Sync)
            {
                ReferenceSnapshotCacheEntry existing;
                if (Entries.TryGetValue(key, out existing))
                {
                    if (existing.SizeBytes == size &&
                        existing.LastWriteUtcTicks == ticks &&
                        existing.ExpiresUtc > now)
                    {
                        _hits++;
                        existing.Hits++;
                        existing.ExpiresUtc = now.Add(TimeToLive);
                        cacheHit = true;
                        return existing.Snapshot;
                    }
                    Entries.Remove(key);
                    _invalidated++;
                }
            }

            // Opening an MXD must happen outside the lock. ArcMap executes
            // these calls on its UI/STA thread; a concurrent miss would only
            // cause one harmless extra read, never a stale cache entry.
            ReferenceStyleSnapshot snapshot = factory();
            if (snapshot == null)
                throw new InvalidOperationException("参考快照读取结果为空。");
            FileInfo after = new FileInfo(path);
            if (!after.Exists || after.Length != size ||
                after.LastWriteTimeUtc.Ticks != ticks)
            {
                // The file changed while it was being read. Return the fresh
                // snapshot but do not cache it under the old signature.
                lock (Sync) { _invalidated++; }
                return snapshot;
            }
            lock (Sync)
            {
                _misses++;
                if (Entries.Count >= MaximumEntries)
                {
                    string oldest = "";
                    DateTime oldestExpiry = DateTime.MaxValue;
                    foreach (KeyValuePair<string, ReferenceSnapshotCacheEntry> pair in Entries)
                    {
                        if (pair.Value.ExpiresUtc < oldestExpiry)
                        {
                            oldestExpiry = pair.Value.ExpiresUtc;
                            oldest = pair.Key;
                        }
                    }
                    if (oldest.Length > 0)
                    {
                        Entries.Remove(oldest);
                        _evicted++;
                    }
                }
                Entries[key] = new ReferenceSnapshotCacheEntry
                {
                    Key = key,
                    SizeBytes = size,
                    LastWriteUtcTicks = ticks,
                    ExpiresUtc = DateTime.UtcNow.Add(TimeToLive),
                    Snapshot = snapshot,
                    Hits = 0
                };
            }
            return snapshot;
        }

        public static Dictionary<string, object> Stats()
        {
            lock (Sync)
            {
                List<object> paths = new List<object>();
                foreach (ReferenceSnapshotCacheEntry entry in Entries.Values)
                {
                    paths.Add(new Dictionary<string, object>
                    {
                        { "path", entry.Key },
                        { "hits", entry.Hits },
                        { "expires_utc", entry.ExpiresUtc.ToString("o", CultureInfo.InvariantCulture) }
                    });
                }
                return new Dictionary<string, object>
                {
                    { "entries", Entries.Count },
                    { "hits", _hits },
                    { "misses", _misses },
                    { "invalidated", _invalidated },
                    { "evicted", _evicted },
                    { "max_entries", MaximumEntries },
                    { "ttl_seconds", (int)TimeToLive.TotalSeconds },
                    { "paths", paths }
                };
            }
        }

        public static void Reset()
        {
            lock (Sync)
            {
                Entries.Clear();
                _hits = 0;
                _misses = 0;
                _invalidated = 0;
                _evicted = 0;
            }
        }
    }
}
