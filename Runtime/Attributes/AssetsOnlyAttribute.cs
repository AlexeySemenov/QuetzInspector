using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Accepts only project assets, never scene objects.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class AssetsOnlyAttribute : Attribute
    {
    }
}