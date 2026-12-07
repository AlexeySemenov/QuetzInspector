using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Replaces the member label with the given text.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    [DontApplyToListElements]
    public sealed class LabelTextAttribute : Attribute
    {
        public string Text;

        public LabelTextAttribute(string text)
        {
            Text = text;
        }
    }
}