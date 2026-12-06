using System;
using System.Collections.Generic;
using System.Text;

namespace RealLight.Performance
{
    /// <summary>One entry of the game's LoadingProfiler (its Event: type, name, ms since the profiler's Reset).</summary>
    public struct LoadEvent
    {
        // LoadingProfiler.Type, by value (IL 2026-11-03).
        public const int BeginLoading = 0, PauseLoading = 1, ContinueLoading = 2, EndLoading = 3,
                         BeginSerialize = 4, EndSerialize = 5, BeginDeserialize = 6, EndDeserialize = 7,
                         BeginAfterDeserialize = 8, EndAfterDeserialize = 9;

        public int Type;
        public string Name;
        public long Ms;

        public LoadEvent(int type, string name, long ms)
        {
            Type = type;
            Name = name;
            Ms = ms;
        }
    }

    /// <summary>A begin..end pair of the profiler, nested as the game nests them.</summary>
    public sealed class LoadSpan
    {
        public string Name;
        public int Depth;
        public long StartMs, EndMs;

        /// <summary>Time between PauseLoading and ContinueLoading inside this span (the game waiting, e.g. for the scenes).</summary>
        public long PausedMs;

        /// <summary>No end event: still open when the profiler was read.</summary>
        public bool Open;

        public long Ms
        {
            get { return EndMs - StartMs; }
        }
    }

    /// <summary>
    /// Pure: turns the game's flat LoadingProfiler event lists into nested spans and log lines.
    /// The game records Begin/End pairs (loading, deserialize, after-deserialize; one profiler per
    /// thread, so pairs nest properly) and Pause/Continue with no name: a pause belongs to the
    /// innermost open span. tools\test-performance-verdict.ps1 checks it on made-up events.
    /// </summary>
    public static class LoadEvents
    {
        public static List<LoadSpan> Pair(IList<LoadEvent> events)
        {
            var spans = new List<LoadSpan>();
            var open = new List<LoadSpan>();
            long pauseStart = -1;
            LoadSpan paused = null;
            long last = 0;

            foreach (LoadEvent e in events)
            {
                last = Math.Max(last, e.Ms);
                switch (e.Type)
                {
                    case LoadEvent.BeginLoading:
                    case LoadEvent.BeginSerialize:
                    case LoadEvent.BeginDeserialize:
                    case LoadEvent.BeginAfterDeserialize:
                    {
                        var span = new LoadSpan { Name = Label(e.Type, e.Name), Depth = open.Count, StartMs = e.Ms, EndMs = e.Ms, Open = true };
                        spans.Add(span);
                        open.Add(span);
                        break;
                    }

                    case LoadEvent.EndLoading:
                    case LoadEvent.EndSerialize:
                    case LoadEvent.EndDeserialize:
                    case LoadEvent.EndAfterDeserialize:
                    {
                        // EndLoading carries no name: it closes the innermost span. The others name
                        // theirs; a mismatch (should not happen) still closes the innermost.
                        if (open.Count == 0)
                            break;
                        LoadSpan span = open[open.Count - 1];
                        open.RemoveAt(open.Count - 1);
                        span.EndMs = e.Ms;
                        span.Open = false;
                        if (paused == span && pauseStart >= 0)
                        {
                            span.PausedMs += e.Ms - pauseStart;
                            pauseStart = -1;
                            paused = null;
                        }
                        break;
                    }

                    case LoadEvent.PauseLoading:
                        if (open.Count > 0 && pauseStart < 0)
                        {
                            paused = open[open.Count - 1];
                            pauseStart = e.Ms;
                        }
                        break;

                    case LoadEvent.ContinueLoading:
                        if (paused != null && pauseStart >= 0)
                        {
                            paused.PausedMs += e.Ms - pauseStart;
                            pauseStart = -1;
                            paused = null;
                        }
                        break;
                }
            }

            foreach (LoadSpan span in open)
                span.EndMs = last;

            return spans;
        }

        private static string Label(int type, string name)
        {
            string n = string.IsNullOrEmpty(name) ? "?" : name;
            switch (type)
            {
                case LoadEvent.BeginDeserialize: return "read " + n;
                case LoadEvent.BeginAfterDeserialize: return "after reading " + n;
                case LoadEvent.BeginSerialize: return "write " + n;
                default: return n;
            }
        }

        /// <summary>
        /// Log lines for one profiler: every span of at least <paramref name="minMs"/> in the
        /// order the game ran them, indented by depth, with its start (s after <paramref name="originMs"/>,
        /// the load's start on this profiler's clock); at most <paramref name="maxLines"/>, the rest summed.
        /// <paramref name="extra"/> (may be null) adds to a span's line (RAM at its end, etc.).
        /// </summary>
        public static List<string> Format(List<LoadSpan> spans, long originMs, long minMs, int maxLines, Func<LoadSpan, string> extra)
        {
            var lines = new List<string>();
            int left = 0;
            long leftMs = 0;
            foreach (LoadSpan s in spans)
            {
                if (s.Ms < minMs)
                    continue;

                if (lines.Count >= maxLines)
                {
                    left++;
                    if (s.Depth == 0)
                        leftMs += s.Ms;
                    continue;
                }

                var sb = new StringBuilder();
                sb.Append('+').Append(Seconds(s.StartMs - originMs)).Append(' ');
                sb.Append(' ', 2 * s.Depth);
                sb.Append(s.Name).Append(' ').Append(Seconds(s.Ms));
                if (s.PausedMs >= minMs)
                    sb.Append(" (of which waiting ").Append(Seconds(s.PausedMs)).Append(')');
                if (s.Open)
                    sb.Append(" (NOT FINISHED when read)");
                if (extra != null)
                {
                    string more = extra(s);
                    if (!string.IsNullOrEmpty(more))
                        sb.Append(" | ").Append(more);
                }

                lines.Add(sb.ToString());
            }

            if (left > 0)
                lines.Add("... " + left + " more of at least " + Seconds(minMs) + (leftMs > 0 ? " (outermost of them " + Seconds(leftMs) + ")" : ""));
            return lines;
        }

        /// <summary>The <paramref name="count"/> longest spans of a depth, longest first: "name 12.3 s, ...".</summary>
        public static string Longest(List<LoadSpan> spans, int depth, int count, long minMs)
        {
            var pick = new List<LoadSpan>();
            foreach (LoadSpan s in spans)
            {
                if (s.Depth == depth && s.Ms >= minMs)
                    pick.Add(s);
            }

            pick.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            var sb = new StringBuilder();
            for (int i = 0; i < pick.Count && i < count; i++)
                sb.Append(i > 0 ? ", " : "").Append(pick[i].Name).Append(' ').Append(Seconds(pick[i].Ms));
            return sb.ToString();
        }

        /// <summary>"0.43 s", "12.3 s", "2:47 min".</summary>
        public static string Seconds(long ms)
        {
            if (ms < 0)
                ms = 0;
            if (ms < 10000)
                return (ms / 1000.0).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + " s";
            if (ms < 120000)
                return (ms / 1000.0).ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " s";
            long s = (ms + 500) / 1000;
            return (s / 60) + ":" + (s % 60).ToString("00") + " min";
        }
    }
}
