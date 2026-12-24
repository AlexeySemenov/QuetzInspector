using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Hides the member while the editor is in play mode.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    [DontApplyToListElements]
    public sealed class HideInPlayModeAttribute : Attribute
    {
    }
}