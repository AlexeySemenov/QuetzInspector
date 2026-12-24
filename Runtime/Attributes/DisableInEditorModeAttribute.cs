using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Shows the member but does not let it be edited while the editor is not in play mode.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    [DontApplyToListElements]
    public sealed class DisableInEditorModeAttribute : Attribute
    {
    }
}