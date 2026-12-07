using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Shows the member only while the condition holds.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class ShowIfAttribute : Attribute
    {
        public string Condition;
        public object Value;
        public bool Animate;

        public ShowIfAttribute(string condition, bool animate = true)
        {
            Condition = condition;
            Animate = animate;
        }

        public ShowIfAttribute(string condition, object optionalValue, bool animate = true)
        {
            Condition = condition;
            Value = optionalValue;
            Animate = animate;
        }
    }
}