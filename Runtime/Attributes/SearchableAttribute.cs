using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Adds a search field that filters the list elements.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    [DontApplyToListElements]
    public sealed class SearchableAttribute : Attribute
    {
    }
}