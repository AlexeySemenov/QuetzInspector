using System;
using System.Collections.Generic;
using System.Diagnostics;
using Unity.Profiling;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>One measured span: wall time, and the managed allocations made on the main thread while it ran.</summary>
    internal struct BaselineSample
    {
        public EventType Pass;
        public double Milliseconds;
        public long Bytes;
        public long Allocations;
        public bool AllocationsValid;
    }

    /// <summary>
    /// Times spans with the high-resolution stopwatch and counts their allocations with the profiler's "GC Allocated In Frame"
    /// and "GC Allocation In Frame Count" counters, whose current values grow live within a frame on Unity 2022.3 and 6000.3
    /// (Spikes.md). System.GC.GetAllocatedBytesForCurrentThread is no use here: Unity's Mono always answers 0. A span never
    /// crosses a frame, so a counter that went backwards means the frame ended inside it, and that span's allocations are
    /// dropped.
    /// </summary>
    internal sealed class BaselineMeter : IDisposable
    {
        private const string BytesCounter = "GC Allocated In Frame";
        private const string CountCounter = "GC Allocation In Frame Count";

        private ProfilerRecorder bytes;
        private ProfilerRecorder count;

        private BaselineMeter()
        {
            bytes = ProfilerRecorder.StartNew(ProfilerCategory.Memory, BytesCounter);
            count = ProfilerRecorder.StartNew(ProfilerCategory.Memory, CountCounter);
        }

        public static string CounterName => $"profiler: {BytesCounter}, {CountCounter}";

        public bool CountsAllocations => bytes.Valid && count.Valid;

        public static BaselineMeter Start()
        {
            return new BaselineMeter();
        }

        public Mark Begin()
        {
            return new Mark(Stopwatch.GetTimestamp(), CountsAllocations ? bytes.CurrentValue : 0L, CountsAllocations ? count.CurrentValue : 0L);
        }

        public BaselineSample End(Mark span, EventType pass)
        {
            long ticks = Stopwatch.GetTimestamp() - span.Ticks;
            BaselineSample sample = new BaselineSample { Pass = pass, Milliseconds = BaselineStats.Milliseconds(ticks, Stopwatch.Frequency) };
            if (CountsAllocations)
            {
                long byteDelta = bytes.CurrentValue - span.Bytes;
                long countDelta = count.CurrentValue - span.Allocations;
                sample.AllocationsValid = byteDelta >= 0L && countDelta >= 0L;
                sample.Bytes = sample.AllocationsValid ? byteDelta : 0L;
                sample.Allocations = sample.AllocationsValid ? countDelta : 0L;
            }

            return sample;
        }

        /// <summary>Wraps a draw so every GUI pass it runs in adds one sample to <paramref name="samples"/>.</summary>
        public Action Measured(Action draw, List<BaselineSample> samples)
        {
            return () =>
            {
                EventType pass = Event.current.type;
                Mark span = Begin();
                try
                {
                    draw();
                }
                finally
                {
                    samples.Add(End(span, pass));
                }
            };
        }

        public void Dispose()
        {
            bytes.Dispose();
            count.Dispose();
        }

        internal readonly struct Mark
        {
            public readonly long Ticks;
            public readonly long Bytes;
            public readonly long Allocations;

            public Mark(long ticks, long bytes, long allocations)
            {
                Ticks = ticks;
                Bytes = bytes;
                Allocations = allocations;
            }
        }
    }
}