using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Calls the named method after the value is changed in the inspector.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class OnValueChangedAttribute : Attribute
    {
        public string Action;
        public bool IncludeChildren;
        public bool InvokeOnUndoRedo = true;

        public OnValueChangedAttribute(string action, bool includeChildren = false)
        {
            Action = action;
            IncludeChildren = includeChildren;
        }
    }
}