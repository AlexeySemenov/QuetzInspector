using PD.QuetzInspector.Editor.Drawing.InlineEditors;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// The inline-editor drawer's part of an inline-editor node (Decisions.md, K30): the objects the targets hold, read on Layout, what that
    /// set allows (a nested tree, a null, objects of different types, a cycle or too deep a nesting), whether the content is drawn this frame,
    /// and the nested tree or editor it is drawn with. Everything here changes on Layout only, so the other events of a frame draw what
    /// Layout reserved.
    /// </summary>
    internal sealed partial class InlineInfo
    {
        /// <summary>Each target's object, read on Layout; reused.</summary>
        internal Object[] Objects;

        /// <summary>What <see cref="Objects"/> allows, as of the last Layout.</summary>
        internal InlineShape Shape;

        /// <summary>The members are drawn this frame: a drawable set, and the editor open or completely hidden.</summary>
        internal bool ContentOpen;

        /// <summary>The nested tree or editor drawing the members; null until the content was first drawn, released when the objects change.</summary>
        internal NestedEntry Entry;

        /// <summary>The cycle or depth guard was logged for this node.</summary>
        internal bool GuardLogged;

        /// <summary>A list element's header label: the ListElementLabelName member's text, empty without one.</summary>
        internal readonly GUIContent HeaderLabel = new GUIContent();

        /// <summary>The header label's object and its dirty count when the label was read; read again when either moves.</summary>
        internal Object HeaderLabelSource;

        internal int HeaderLabelDirtyCount = -1;
    }
}