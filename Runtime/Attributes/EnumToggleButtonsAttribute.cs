using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws an enum as a row of toggle buttons.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class EnumToggleButtonsAttribute : Attribute
    {
    }
}