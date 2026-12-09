using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws members with the same group id under a title; a path such as "Title/Row" nests groups inside it.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = true, Inherited = true)]
    public sealed class TitleGroupAttribute : PropertyGroupAttribute
    {
        public TitleGroupAttribute(string title) : base(title, 0)
        {
        }
    }
}