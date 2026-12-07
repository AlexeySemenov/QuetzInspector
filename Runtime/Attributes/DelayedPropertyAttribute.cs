using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Applies a text or number edit when it is committed rather than on every keystroke.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class DelayedPropertyAttribute : Attribute
    {
    }
}