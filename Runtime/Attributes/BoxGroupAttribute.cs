using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws members with the same group id inside a box.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public sealed class BoxGroupAttribute : PropertyGroupAttribute
    {
        public bool ShowLabel;
        public bool CenterLabel;

        public BoxGroupAttribute(string group, bool showLabel = true, bool centerLabel = false, float order = 0) : base(group, order)
        {
            ShowLabel = showLabel;
            CenterLabel = centerLabel;
        }
    }
}