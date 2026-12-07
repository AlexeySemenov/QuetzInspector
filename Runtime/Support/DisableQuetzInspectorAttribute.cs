using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Keeps Unity's default inspector for this type and its subclasses.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class DisableQuetzInspectorAttribute : Attribute
    {
    }
}