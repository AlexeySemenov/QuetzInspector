using System;
using PD.QuetzInspector.Editor.Drawing.ManagedReferences;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// The managed-reference drawer's part of a managed-reference node (Decisions.md, K29): what the reference holds as of the last Layout (a
    /// value, null, types that differ between the targets, a type that no longer loads, the object an earlier slot holds), whether its members
    /// are drawn this frame, and the header's text, made again only when target 0's reference id or that state moves (the reference box's text
    /// when the earlier slot moves). Everything here changes on Layout only, except the header's last rects, taken on Repaint for a Change Type
    /// the context menu asks for.
    /// </summary>
    internal sealed partial class ManagedInfo
    {
        /// <summary>What the reference holds, as of the last Layout.</summary>
        internal ManagedShape Shape;

        /// <summary>The members are drawn this frame: a value, and the node open, inline or flat.</summary>
        internal bool ContentOpen;

        /// <summary>The runtime type of target 0's value when the header was made; null for no value.</summary>
        internal Type ValueType;

        /// <summary>The missing type's message of target 0's slot (Decisions.md, D18), or null.</summary>
        internal string MissingMessage;

        /// <summary>The header's type text and class icon.</summary>
        internal readonly GUIContent Header = new GUIContent();

        /// <summary>The reference id and shape the header text was made for.</summary>
        internal long HeaderRid = long.MinValue;

        internal ManagedShape HeaderShape;

        /// <summary>The slot's SerializedProperty path, read once.</summary>
        internal string PropertyPath;

        /// <summary>
        /// Where a Change Type from the context menu opens the picker, in screen space at the last Repaint: the type cell, or the header row when
        /// the header draws none (a value under HideReferenceObjectPicker).
        /// </summary>
        internal Rect TypeCellScreenRect;

        /// <summary>The slot that held target 0's object earlier in the tree's pass (an alias, drawn as a reference box), or null.</summary>
        internal QuetzProperty ReferenceOf;

        /// <summary>The reference box's text: "Reference to" and the first slot's path in Odin's form.</summary>
        internal readonly GUIContent ReferenceLabel = new GUIContent();

        /// <summary>A Change Type asked for outside any GUI pass: the picker opens on the node's next Layout.</summary>
        internal bool PickPending;
    }
}