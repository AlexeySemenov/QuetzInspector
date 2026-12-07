using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws a Vector2 as a range slider between two limits.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class MinMaxSliderAttribute : Attribute
    {
        public float MinValue;
        public float MaxValue;
        public bool ShowFields;

        public MinMaxSliderAttribute(float minValue, float maxValue, bool showFields = false)
        {
            MinValue = minValue;
            MaxValue = maxValue;
            ShowFields = showFields;
        }
    }
}