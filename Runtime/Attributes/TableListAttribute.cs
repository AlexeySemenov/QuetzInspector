using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws a list of classes as a table with one column per member.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class TableListAttribute : Attribute
    {
    }
}