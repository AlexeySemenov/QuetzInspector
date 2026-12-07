using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Makes the member read-only while the condition holds.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class DisableIfAttribute : Attribute
    {
        public string Condition;
        public object Value;

        public DisableIfAttribute(string condition)
        {
            Condition = condition;
        }

        public DisableIfAttribute(string condition, object optionalValue)
        {
            Condition = condition;
            Value = optionalValue;
        }
    }
}