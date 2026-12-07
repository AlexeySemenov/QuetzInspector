using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws a field or property that Unity does not serialize.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public class ShowInInspectorAttribute : Attribute
    {
    }
}