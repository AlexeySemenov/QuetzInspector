using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Sets the label width for the member and everything drawn inside it.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    [DontApplyToListElements]
    public sealed class LabelWidthAttribute : Attribute
    {
        public float Width;

        public LabelWidthAttribute(float width)
        {
            Width = width;
        }
    }
}