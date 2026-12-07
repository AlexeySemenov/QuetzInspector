using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Kept for source compatibility; it changes nothing.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class DoNotDrawAsReferenceAttribute : Attribute
    {
    }
}