using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>Order statistics of a sample. The median and the 90th percentile are the nearest-rank values, so they are measured samples.</summary>
    internal static class BaselineStats
    {
        public static BaselineStat Of(List<double> samples)
        {
            BaselineStat stat = new BaselineStat { n = samples.Count };
            if (samples.Count == 0)
            {
                return stat;
            }

            List<double> sorted = new List<double>(samples);
            sorted.Sort();
            double sum = 0d;
            foreach (double value in sorted)
            {
                sum += value;
            }

            stat.min = Round(sorted[0]);
            stat.max = Round(sorted[sorted.Count - 1]);
            stat.median = Round(Rank(sorted, 0.5d));
            stat.p90 = Round(Rank(sorted, 0.9d));
            stat.mean = Round(sum / sorted.Count);
            return stat;
        }

        public static double Milliseconds(long ticks, long frequency)
        {
            return ticks * 1000d / frequency;
        }

        private static double Rank(List<double> sorted, double fraction)
        {
            int index = (int)Math.Ceiling(fraction * sorted.Count) - 1;
            return sorted[Math.Max(0, Math.Min(sorted.Count - 1, index))];
        }

        private static double Round(double value)
        {
            return Math.Round(value, 4, MidpointRounding.AwayFromZero);
        }
    }
}