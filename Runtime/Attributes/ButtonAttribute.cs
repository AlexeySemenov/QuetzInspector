using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws a parameterless method as a button.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class ButtonAttribute : ShowInInspectorAttribute
    {
        public string Name;
        public int ButtonHeight;
        public bool DirtyOnClick = true;

        public ButtonAttribute()
        {
        }

        public ButtonAttribute(string name)
        {
            Name = name;
        }

        public ButtonAttribute(string name, ButtonSizes buttonSize)
        {
            Name = name;
            ButtonHeight = (int)buttonSize;
        }
    }
}