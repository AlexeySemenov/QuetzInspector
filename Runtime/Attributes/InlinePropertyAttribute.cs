using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws the members of a class or struct inline, to the right of its label.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = false)]
    public sealed class InlinePropertyAttribute : Attribute
    {
        public int LabelWidth;
    }
}