using System.Diagnostics;
using Keen.VRage.Library.Mathematics;

namespace SE2WelderHighlight;

/// <summary>What a highlight marks.</summary>
internal enum HighlightKind
{
    /// <summary>A block the welder could not build or repair.</summary>
    Obstructed,
    /// <summary>Something in the way of such a block.</summary>
    Obstructing,
}

/// <summary>A world-space oriented box to outline. Plugin-owned, so logic never holds game types.</summary>
internal readonly record struct HighlightBox(Vector3D Center, Vector3D HalfExtents, Quaternion Rotation);

/// <summary>
/// The active highlights. Written on the engine thread when an obstruction is reported, read by the
/// per-frame draw hook. Each key (an entity or block id) keeps one box; re-reporting it restarts its timer.
/// </summary>
internal static class Highlights
{
    private sealed class Entry
    {
        public HighlightBox Box;
        public HighlightKind Kind;
        public long ExpiresAt;
    }

    private static readonly object Lock = new();
    private static readonly Dictionary<long, Entry> Active = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static int Count
    {
        get { lock (Lock) return Active.Count; }
    }

    /// <summary>Adds or refreshes a highlight for <see cref="Settings.HighlightSeconds"/>.</summary>
    public static void Add(long key, HighlightBox box, HighlightKind kind)
    {
        long expires = Clock.ElapsedMilliseconds + (long)(Settings.Current.HighlightSeconds * 1000);
        lock (Lock)
        {
            // A block reported as obstructed stays "obstructed" even if it also shows up as obstructing.
            if (Active.TryGetValue(key, out var e))
            {
                e.Box = box;
                e.ExpiresAt = expires;
                if (kind == HighlightKind.Obstructed)
                    e.Kind = kind;
            }
            else
            {
                Active[key] = new Entry { Box = box, Kind = kind, ExpiresAt = expires };
            }
        }
    }

    public static void Clear()
    {
        lock (Lock) Active.Clear();
    }

    /// <summary>Drops expired highlights and fills <paramref name="into"/> with the live ones.</summary>
    public static void Snapshot(List<(HighlightBox Box, HighlightKind Kind)> into)
    {
        into.Clear();
        long now = Clock.ElapsedMilliseconds;
        lock (Lock)
        {
            if (Active.Count == 0)
                return;
            List<long>? expired = null;
            foreach (var (key, e) in Active)
            {
                if (e.ExpiresAt <= now)
                    (expired ??= new()).Add(key);
                else
                    into.Add((e.Box, e.Kind));
            }
            if (expired != null)
                foreach (long k in expired)
                    Active.Remove(k);
        }
    }
}
