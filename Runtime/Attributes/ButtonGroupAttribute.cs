using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws parameterless methods with the same group id as buttons in one row.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
    public sealed class ButtonGroupAttribute : PropertyGroupAttribute
    {
        public ButtonGroupAttribute(string group = "_DefaultGroup", float order = 0) : base(group, order)
        {
        }
    }
}