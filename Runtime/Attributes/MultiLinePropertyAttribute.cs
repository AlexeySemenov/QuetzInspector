using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws a string as a text area of the given number of lines.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class MultiLinePropertyAttribute : Attribute
    {
        public int Lines;

        public MultiLinePropertyAttribute(int lines = 3)
        {
            Lines = lines;
        }
    }
}