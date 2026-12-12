using System;
using System.Collections;
using PD.QuetzInspector.Editor.State;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// What a list node keeps between frames: its settings, its element type, Unity's Array.size property (found once) and the size its
    /// children were built with (ShapeCheck). A table keeps its own settings too, and draws with their list form while its header's toggle shows
    /// it as a list (Decisions.md, K36). Partial: the list drawer keeps its own per-node state in its own part.
    /// </summary>
    internal sealed partial class ListInfo
    {
        /// <summary>A table's own settings; null for a list.</summary>
        public readonly ListSettings TableSettings;

        /// <summary>The declared element type; null for a native array Unity serializes without a managed field.</summary>
        public readonly Type ElementType;

        /// <summary>The list's Array.size property: a length that differs between targets, the prefab override of the length.</summary>
        public readonly SerializedProperty SizeProperty;

        /// <summary>The smallest size over the targets when the children were built, once <see cref="HasBaseline"/>.</summary>
        public int BuiltCount;

        public bool HasBaseline;

        public ListInfo(ListSettings settings, Type elementType, SerializedProperty sizeProperty)
        {
            Settings = settings;
            TableSettings = settings.IsTable ? settings : null;
            ElementType = elementType;
            SizeProperty = sizeProperty;
        }

        /// <summary>The settings the list draws with: its member's, or a table's list form while the table is drawn as a list.</summary>
        public ListSettings Settings { get; private set; }

        /// <summary>A table drawn as a list (its header's toggle).</summary>
        public bool IsTableAsList => TableSettings != null && !Settings.IsTable;

        /// <summary>Draws a table as a list or as a table from now on; a no-op for a list.</summary>
        public void SetTableAsList(bool asList)
        {
            if (TableSettings != null)
            {
                Settings = asList ? TableSettings.ListForm : TableSettings;
            }
        }

        /// <summary>The next Layout takes the current size as the baseline without reporting it (Decisions.md, K26).</summary>
        public void ClearBaseline()
        {
            HasBaseline = false;
        }

        /// <summary>
        /// The list's length on one target as Unity serializes it: a null list counts as empty, since Unity serializes it so and Odin shows it
        /// so, except a [SerializeReference] list, which Unity keeps null: -1, as for a list that cannot be read.
        /// </summary>
        public static int LiveCount(QuetzProperty list, int target)
        {
            if (PropertyPathWalker.TryGetValue(list, target, out object value) && value is ICollection collection)
            {
                return collection.Count;
            }

            return value == null && list.SerializedProperty != null && !IsReferenceList(list) ? 0 : -1;
        }

        private static bool IsReferenceList(QuetzProperty list)
        {
            return list.Member != null && list.Member.HasAttribute<SerializeReference>();
        }
    }

    /// <summary>
    /// What a managed-reference node keeps between frames: the runtime type its children were built over and the reference id they were built
    /// for (ShapeCheck). Partial: the managed-reference drawer keeps its own per-node state in its own part.
    /// </summary>
    internal sealed partial class ManagedInfo
    {
        /// <summary>The runtime type of target 0's value when the children were built; null for a null reference.</summary>
        public Type RuntimeType;

        /// <summary>Target 0's managedReferenceId when the children were built, once <see cref="HasBaseline"/>.</summary>
        public long BuiltRid;

        public bool HasBaseline;

        /// <summary>The next Layout takes the current reference as the baseline without reporting it (Decisions.md, K26).</summary>
        public void ClearBaseline()
        {
            HasBaseline = false;
        }
    }

    /// <summary>What an inline-editor node keeps: its attribute. Partial: the inline-editor drawer keeps its own per-node state in its own part.</summary>
    internal sealed partial class InlineInfo
    {
        public readonly InlineEditorAttribute Attribute;

        public InlineInfo(InlineEditorAttribute attribute)
        {
            Attribute = attribute;
        }
    }
}