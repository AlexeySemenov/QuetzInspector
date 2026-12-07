using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Moves the member up (lower values) or down (higher values) among its siblings.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class PropertyOrderAttribute : Attribute
    {
        public float Order;

        public PropertyOrderAttribute(float order)
        {
            Order = order;
        }
    }
}