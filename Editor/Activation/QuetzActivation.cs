using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>Decides which types Quetz draws; every other type keeps Unity's default inspector.</summary>
    internal static class QuetzActivation
    {
        private static readonly Dictionary<Type, string> reasons = new Dictionary<Type, string>();
        private static InspectorFeatureScanner scanner;

        public static bool IsActivated(Type type)
        {
            return IsActivated(type, out _);
        }

        /// <summary>Cached per domain with one scanner; <paramref name="reason"/> says which attribute, member or field type needs Quetz.</summary>
        public static bool IsActivated(Type type, out string reason)
        {
            reason = null;
            if (type == null)
            {
                return false;
            }

            // Every GUI event of an activated inspector asks: the cached answer comes first, excluded types included.
            if (reasons.TryGetValue(type, out reason))
            {
                return reason != null;
            }

            if (!QuetzFeatures.IsExcluded(type))
            {
                scanner = scanner ?? QuetzFeatures.CreateScanner();
                scanner.IsNeeded(type, out reason);
            }

            reasons.Add(type, reason);
            return reason != null;
        }
    }
}