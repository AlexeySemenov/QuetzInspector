using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Clamps an edited number, or each vector component, to a maximum. Viewing never clamps.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class MaxValueAttribute : Attribute
    {
        public double MaxValue;
        public string Expression;

        public MaxValueAttribute(double maxValue)
        {
            MaxValue = maxValue;
        }

        public MaxValueAttribute(string expression)
        {
            Expression = expression;
        }
    }
}