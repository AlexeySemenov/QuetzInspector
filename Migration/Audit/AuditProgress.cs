using System;
using System.Diagnostics;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// The cancellable progress bar of a capture, shown only outside batch mode and redrawn at most ten times a second. Stages map
    /// their own 0..1 onto a slice of the bar. Main thread only.
    /// </summary>
    internal sealed class AuditProgress : IDisposable
    {
        private const string Title = "Quetz reference audit";
        private const long IntervalMilliseconds = 100L;

        private readonly bool visible;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private long shownAt = -IntervalMilliseconds;

        public AuditProgress(bool visible)
        {
            this.visible = visible;
        }

        public bool Cancelled { get; private set; }

        /// <summary>False once the person pressed Cancel.</summary>
        public bool Report(float fraction, string info)
        {
            if (Cancelled)
            {
                return false;
            }

            if (!visible)
            {
                return true;
            }

            long now = clock.ElapsedMilliseconds;
            if (now - shownAt < IntervalMilliseconds)
            {
                return true;
            }

            shownAt = now;
            Cancelled = EditorUtility.DisplayCancelableProgressBar(Title, info ?? string.Empty, Mathf.Clamp01(fraction));
            return !Cancelled;
        }

        /// <summary>A callback that reports a stage's own progress as the slice [from, to] of the bar.</summary>
        public Func<float, string, bool> Stage(float from, float to, string label)
        {
            return AuditTextCapture.Slice(Report, from, to, label);
        }

        public void Dispose()
        {
            if (visible)
            {
                EditorUtility.ClearProgressBar();
            }
        }
    }
}