using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Shows an error while the value is null, a missing reference, an empty string or an empty managed reference.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class RequiredAttribute : Attribute
    {
    }
}