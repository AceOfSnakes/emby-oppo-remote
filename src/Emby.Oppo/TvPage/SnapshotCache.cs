using System;
using System.Threading;
using System.Threading.Tasks;

namespace Emby.Oppo.TvPage
{
    /// <summary>
    /// The library snapshot, rebuilt at most every <see cref="Ttl"/>. The first call builds it (nothing to show before); after
    /// that an old snapshot is served at once while ONE background build replaces it, so no key or scene ever waits for
    /// the library read. <see cref="Invalidate"/> marks it old (the next call starts the rebuild).
    /// </summary>
    internal sealed class SnapshotCache
    {
        private readonly Func<TvSnapshot> _build;
        private readonly Func<DateTime> _now;
        private readonly Action<Exception> _onError;
        private readonly object _lock = new object();
        private TvSnapshot _snapshot;
        private DateTime _built = DateTime.MinValue;
        private bool _building;
        private int _builds;
        public TimeSpan Ttl = TimeSpan.FromSeconds(45);
        /// <summary>Tests: run the rebuild on the calling thread.</summary>
        public bool Synchronous;

        public SnapshotCache(Func<TvSnapshot> build, Func<DateTime> now = null, Action<Exception> onError = null)
        {
            _build = build; _now = now ?? (() => DateTime.UtcNow); _onError = onError ?? (_ => { });
        }

        public int Builds => Volatile.Read(ref _builds);

        public void Invalidate() { lock (_lock) _built = DateTime.MinValue; }

        public TvSnapshot Get()
        {
            bool first;
            lock (_lock)
            {
                first = _snapshot == null;
                if (!first && (_now() - _built < Ttl || _building)) return _snapshot;
                if (!first) _building = true;
                else if (_building) { }          // (cannot happen: the first build holds the lock)
            }
            if (first) return Rebuild(true);
            if (Synchronous) return Rebuild(false);
            Task.Run(() => Rebuild(false));
            lock (_lock) return _snapshot;
        }

        private TvSnapshot Rebuild(bool holdLock)
        {
            TvSnapshot fresh = null;
            try { fresh = _build(); Interlocked.Increment(ref _builds); }
            catch (Exception ex) { _onError(ex); }
            lock (_lock)
            {
                if (fresh != null) _snapshot = fresh;
                else if (_snapshot == null) _snapshot = new TvSnapshot();
                _built = _now();
                _building = false;
                return _snapshot;
            }
        }
    }
}
