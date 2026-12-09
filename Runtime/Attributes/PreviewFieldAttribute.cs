using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws an object field as a square preview of the given height.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class PreviewFieldAttribute : Attribute
    {
        public float Height;
        public ObjectFieldAlignment Alignment;

        public PreviewFieldAttribute()
        {
        }

        public PreviewFieldAttribute(float height, ObjectFieldAlignment alignment)
        {
            Height = height;
            Alignment = alignment;
        }

        public PreviewFieldAttribute(ObjectFieldAlignment alignment)
        {
            Alignment = alignment;
        }
    }
}