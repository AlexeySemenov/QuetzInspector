using System;
using System.Diagnostics;

namespace PD.QuetzInspector
{
    /// <summary>Draws the editor of the referenced object inline, below or instead of its object field.</summary>
    [Conditional("UNITY_EDITOR")]
    [AttributeUsage(AttributeTargets.All, AllowMultiple = false, Inherited = true)]
    public sealed class InlineEditorAttribute : Attribute
    {
        public InlineEditorModes InlineEditorMode;
        public InlineEditorObjectFieldModes ObjectFieldMode;

        public bool Expanded { get; set; }

        public InlineEditorAttribute(InlineEditorObjectFieldModes objectFieldMode) : this(InlineEditorModes.GUIOnly, objectFieldMode)
        {
        }

        public InlineEditorAttribute(InlineEditorModes inlineEditorMode = InlineEditorModes.GUIOnly, InlineEditorObjectFieldModes objectFieldMode = InlineEditorObjectFieldModes.Boxed)
        {
            InlineEditorMode = inlineEditorMode;
            ObjectFieldMode = objectFieldMode;
        }
    }
}