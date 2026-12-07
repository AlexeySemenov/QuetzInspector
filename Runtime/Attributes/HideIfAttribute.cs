using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Hides the member while the condition holds.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class HideIfAttribute : Attribute
    {
        public string Condition;
        public object Value;
        public bool Animate;

        public HideIfAttribute(string condition, bool animate = true)
        {
            Condition = condition;
            Animate = animate;
        }

        public HideIfAttribute(string condition, object optionalValue, bool animate = true)
        {
            Condition = condition;
            Value = optionalValue;
            Animate = animate;
        }
    }
}