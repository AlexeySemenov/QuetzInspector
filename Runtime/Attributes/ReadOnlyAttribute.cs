using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws the member, and every element of a list, without letting it be edited.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class ReadOnlyAttribute : Attribute
    {
    }
}