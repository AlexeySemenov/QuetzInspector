using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// The form and label of each list element (Decisions.md, L22, Q11). A single-line element (a leaf, an object, an enum, a vector) has no
    /// label; ShowIndexLabels names it with its index. A composite without ListElementLabelName and index labels is flat: no header, its members
    /// from the row's top (an InlineProperty without a label column); with either it is a foldout titled with the label member's value or the
    /// index. An InlineProperty element keeps its form and shows the index or the label member's value in its label column. An inline-editor
    /// element is recorded as "&lt;List label&gt; [i]" whatever its header shows; a managed reference gets the same text, drawn without it, and
    /// its own drawer decides when the record hides it. A PreviewField, MultiLineProperty or TextArea element is drawn without a label and recorded as "&lt;List label&gt; [i]", as Odin
    /// records it. The forms are applied once per build of the children; label member values are read on Layout for the drawn rows only.
    /// </summary>
    internal static class ListLabels
    {
        private static readonly List<string> indexTexts = new List<string>();
        private static readonly GuardedText formatter = new GuardedText();

        /// <summary>The index label "i", cached per number.</summary>
        public static string IndexText(int index)
        {
            while (indexTexts.Count <= index)
            {
                indexTexts.Add(indexTexts.Count.ToString(CultureInfo.InvariantCulture));
            }

            return indexTexts[index];
        }

        /// <summary>Applies the element forms and fixed labels to children just built; a no-op for children already prepared.</summary>
        public static void Prepare(QuetzProperty list, List<QuetzProperty> children)
        {
            ListInfo info = list.List;
            bool prefixMoved = RefreshPrefix(list, info);
            if (ReferenceEquals(info.PreparedChildren, children) && !prefixMoved)
            {
                return;
            }

            bool fresh = !ReferenceEquals(info.PreparedChildren, children);
            info.PreparedChildren = children;
            ListSettings settings = info.Settings;
            bool named = !string.IsNullOrEmpty(settings.ListElementLabelName);
            for (int i = 0; i < children.Count; i++)
            {
                QuetzProperty element = children[i];
                if (fresh)
                {
                    ApplyForm(element, settings.ShowIndexLabels, named);
                }

                if (UsesListName(element))
                {
                    element.State.Label.text = info.ElementLabelPrefix + "[" + IndexText(element.ElementIndex) + "]";
                }
            }
        }

        /// <summary>
        /// Layout, for the drawn rows: the ListElementLabelName text of each row that shows one, read on target 0's element ("" for null, the
        /// value's text otherwise).
        /// </summary>
        public static void Refresh(QuetzProperty list, IReadOnlyList<QuetzProperty> children)
        {
            ListInfo info = list.List;
            string name = info.Settings.ListElementLabelName;
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            for (int r = 0; r < info.RowCount; r++)
            {
                QuetzProperty element = children[info.Rows[r]];
                if (!ShowsLabelName(element))
                {
                    continue;
                }

                string text = LabelNameText(list, info, element, name);
                if (!string.Equals(element.State.Label.text, text, System.StringComparison.Ordinal))
                {
                    element.State.Label.text = text;
                }
            }
        }

        /// <summary>A PreviewField, MultiLineProperty or TextArea element: drawn without its label, recorded with "&lt;List label&gt; [i]".</summary>
        public static bool RecordsLabelOnly(QuetzProperty element)
        {
            return element.Kind == PropertyKind.Leaf && element.Member != null &&
                (element.Member.HasAttribute<PreviewFieldAttribute>() || element.Member.HasAttribute<MultiLinePropertyAttribute>() ||
                    element.Member.HasAttribute<TextAreaAttribute>());
        }

        private static void ApplyForm(QuetzProperty element, bool indexLabels, bool named)
        {
            PropertyState state = element.State;
            switch (element.Kind)
            {
                case PropertyKind.InlineEditor:
                    // Q11: recorded as "<List label> [i]"; the inline editor's header shows its own label.
                    state.LabelHidden = false;
                    return;
                case PropertyKind.ManagedReference:
                    // L22: drawn without a label (ManagedReferenceDrawer); recorded as "<List label> [i]" unless open (RecordsLabelHidden).
                    state.LabelHidden = false;
                    return;
                case PropertyKind.Composite:
                    if (element.IsInline)
                    {
                        // InlineProperty: the index or the label member's value in the label column, else no label column.
                        state.LabelHidden = !indexLabels && !named;
                        SetIndexLabel(element, indexLabels && !named);
                        return;
                    }

                    if (indexLabels || named)
                    {
                        state.LabelHidden = false;
                        SetIndexLabel(element, !named);
                        return;
                    }

                    // Flat: the members from the row's top, without a header or a label column.
                    element.IsInline = true;
                    state.LabelHidden = true;
                    return;
                default:
                    if (RecordsLabelOnly(element))
                    {
                        state.LabelHidden = false;
                        return;
                    }

                    state.LabelHidden = !indexLabels && !named;
                    SetIndexLabel(element, indexLabels && !named);
                    return;
            }
        }

        private static void SetIndexLabel(QuetzProperty element, bool index)
        {
            element.State.Label.text = index ? IndexText(element.ElementIndex) : string.Empty;
        }

        /// <summary>Whether the element's label is "&lt;List label&gt; [i]": an inline editor, a managed reference, a label-only element.</summary>
        private static bool UsesListName(QuetzProperty element)
        {
            return element.Kind == PropertyKind.InlineEditor || element.Kind == PropertyKind.ManagedReference || RecordsLabelOnly(element);
        }

        private static bool ShowsLabelName(QuetzProperty element)
        {
            return !element.State.LabelHidden && !UsesListName(element);
        }

        /// <summary>The list label's prefix for "&lt;List label&gt; [i]"; true when it changed since the elements were labelled.</summary>
        private static bool RefreshPrefix(QuetzProperty list, ListInfo info)
        {
            string label = list.State.Label.text ?? string.Empty;
            if (info.ElementLabelPrefix != null && string.Equals(info.ElementLabelSource, label, System.StringComparison.Ordinal))
            {
                return false;
            }

            info.ElementLabelSource = label;
            info.ElementLabelPrefix = label + " ";
            return true;
        }

        private static string LabelNameText(QuetzProperty list, ListInfo info, QuetzProperty element, string name)
        {
            if (!PropertyPathWalker.TryGetValue(element, 0, out object value) || value == null)
            {
                return string.Empty;
            }

            if (info.LabelName == null)
            {
                info.LabelName = ValueSlot.Create(name, SlotKeys.Make(list.Member?.Member?.DeclaringType, list.Name, "ListDrawerSettings", "ListElementLabelName", name));
            }

            if (info.LabelName == null || !info.LabelName.TryEvaluate(value, out object label, out _) || label == null)
            {
                return string.Empty;
            }

            if (label is string text)
            {
                return text;
            }

            info.LabelNameKey ??= "list-label:" + TypeNames.Format(list.Tree.RootType) + "." + list.Path;
            return formatter.TryFormat(label, info.LabelNameKey, out string formatted) ? formatted : string.Empty;
        }
    }
}