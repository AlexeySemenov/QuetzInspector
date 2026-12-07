using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Adds a dropdown of the project assets that fit the field.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class AssetSelectorAttribute : Attribute
    {
        public bool FlattenTreeView;
    }
}