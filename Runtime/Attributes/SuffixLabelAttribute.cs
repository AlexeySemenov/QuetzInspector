using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws a grey label after the value, or over its right edge when Overlay is set.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = false)]
    public sealed class SuffixLabelAttribute : Attribute
    {
        public string Label;
        public bool Overlay;

        public SuffixLabelAttribute(string label, bool overlay = false)
        {
            Label = label;
            Overlay = overlay;
        }
    }
}