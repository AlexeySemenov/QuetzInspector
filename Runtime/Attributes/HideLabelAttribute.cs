using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws the member without its label.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class HideLabelAttribute : Attribute
    {
    }
}