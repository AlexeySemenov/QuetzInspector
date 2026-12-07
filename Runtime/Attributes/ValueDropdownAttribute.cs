using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Picks the value from the items the named member returns.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class ValueDropdownAttribute : Attribute
    {
        public string ValuesGetter;

        public ValueDropdownAttribute(string valuesGetter)
        {
            ValuesGetter = valuesGetter;
        }
    }
}