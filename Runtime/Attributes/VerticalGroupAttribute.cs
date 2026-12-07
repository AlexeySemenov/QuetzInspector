using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Stacks members with the same group id; a path such as "Row/Column" nests it in another group.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public sealed class VerticalGroupAttribute : PropertyGroupAttribute
    {
        public VerticalGroupAttribute(string groupId, float order = 0) : base(groupId, order)
        {
        }
    }
}