using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Makes the member editable only while the condition holds.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    [DontApplyToListElements]
    public sealed class EnableIfAttribute : Attribute
    {
        public string Condition;
        public object Value;

        public EnableIfAttribute(string condition)
        {
            Condition = condition;
        }

        public EnableIfAttribute(string condition, object optionalValue)
        {
            Condition = condition;
            Value = optionalValue;
        }
    }
}