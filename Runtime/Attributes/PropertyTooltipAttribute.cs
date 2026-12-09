using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Shows the given text as the member's tooltip.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    [DontApplyToListElements]
    public sealed class PropertyTooltipAttribute : Attribute
    {
        public string Tooltip;

        public PropertyTooltipAttribute(string tooltip)
        {
            Tooltip = tooltip;
        }
    }
}