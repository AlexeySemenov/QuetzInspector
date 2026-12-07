using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws members with the same group id in one row.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public sealed class HorizontalGroupAttribute : PropertyGroupAttribute
    {
        public float Width;
        public float MarginLeft;
        public float MarginRight;

        public HorizontalGroupAttribute(float width = 0, int marginLeft = 0, int marginRight = 0, float order = 0) : this("_DefaultHorizontalGroup", width, marginLeft, marginRight, order)
        {
        }

        public HorizontalGroupAttribute(string group, float width = 0, int marginLeft = 0, int marginRight = 0, float order = 0) : base(group, order)
        {
            Width = width;
            MarginLeft = marginLeft;
            MarginRight = marginRight;
        }
    }
}