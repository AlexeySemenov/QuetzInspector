using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Hides the type picker of a managed reference.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class HideReferenceObjectPickerAttribute : Attribute
    {
    }
}