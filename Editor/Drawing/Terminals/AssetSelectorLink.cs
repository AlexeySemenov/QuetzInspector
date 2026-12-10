using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Popups;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// AssetSelector on a Unity-object member (Decisions.md Q18): an 18 px field row with the label, then over the value column an 18 px
    /// vertical-ellipsis button and Unity's object field after it, which takes no scene object. The button opens <see cref="SelectorPopup"/> as
    /// wide as the value column, always with a search field and no None row: with FlattenTreeView a flat list of full paths, otherwise the
    /// paths as an indented list under Assets and Packages, folders as headings. The candidates are found on the click (AssetCandidates) and
    /// kept until the project changes. A pick comes back through <see cref="PopupAnswer"/> and is written to every target as the event's
    /// pending write. Odin records the member's label as hidden (QuetzProperty.RecordsLabelHidden); the label is drawn.
    /// </summary>
    internal sealed class AssetSelectorLink : DrawerLink
    {
        private const float ButtonWidth = 18f;
        private static readonly GUIContent dots = new GUIContent("\u22EE", "Select an asset");
        private static GUIStyle buttonStyle;
        private static bool stylesForProSkin;

        private readonly bool flat;

        private AssetSelectorLink(bool flat)
        {
            this.flat = flat;
        }

        /// <summary>The terminal of a node AssetSelector draws.</summary>
        public static AssetSelectorLink Create(QuetzProperty node)
        {
            AssetSelectorAttribute attribute = node.Member?.GetAttribute<AssetSelectorAttribute>();
            return attribute == null ? null : new AssetSelectorLink(attribute.FlattenTreeView);
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            Rect field = ValueDropdownLink.ValueColumn(node, row, label);
            Rect button = new Rect(field.x, field.y, ButtonWidth, field.height);
            Rect objectRect = new Rect(field.x + ButtonWidth, field.y, Mathf.Max(0f, field.width - ButtonWidth), field.height);
            Type declared = node.ValueType != null && typeof(Object).IsAssignableFrom(node.ValueType) ? node.ValueType : typeof(Object);
            if (PopupAnswer.TryTake(node, out object answer))
            {
                Write(node, answer, declared);
            }

            bool clicked;
            using (IndentScope.Set(0))
            {
                if (node.Kind == PropertyKind.Reflected)
                {
                    DrawReflected(node, objectRect, declared);
                }
                else
                {
                    DrawSerialized(node, objectRect, declared);
                }

                clicked = GUI.Button(button, dots, ButtonStyle());
            }

            if (clicked)
            {
                // Opening the popup ends the GUI event.
                Open(node, field, declared);
            }

            return true;
        }

        private static void DrawSerialized(QuetzProperty node, Rect rect, Type declared)
        {
            SerializedProperty property = node.SerializedProperty;
            Object before = property.objectReferenceValue;
            bool mixed = property.hasMultipleDifferentValues;
            using (new PropertyScope(rect, GUIContent.none, property))
            using (new MixedValueScope(mixed))
            {
                EditorGUI.BeginChangeCheck();
                Object picked = EditorGUI.ObjectField(rect, GUIContent.none, before, declared, false);
                if (!EditorGUI.EndChangeCheck() || picked == before && !mixed)
                {
                    return;
                }

                property.objectReferenceValue = picked;
            }

            ValueChangeTracker.MarkChanged(node);
        }

        private static void DrawReflected(QuetzProperty node, Rect rect, Type declared)
        {
            object[] values = node.State.ReflectedValues;
            Object value = values != null && values.Length > 0 ? values[0] as Object : null;
            Object picked;
            bool changed;
            using (new MixedValueScope(node.State.IsMixed))
            {
                EditorGUI.BeginChangeCheck();
                picked = EditorGUI.ObjectField(rect, GUIContent.none, value, declared, false);
                changed = EditorGUI.EndChangeCheck();
            }

            if (changed && node.State.Editable && (node.State.IsMixed || picked != value))
            {
                ReflectedWriter.Enqueue(node, -1, picked);
            }
        }

        /// <summary>A pick: written to every target when it differs from the value or the targets differ; nothing that is not a <paramref name="declared"/>.</summary>
        private static void Write(QuetzProperty node, object answer, Type declared)
        {
            Object picked = answer as Object;
            if (!node.State.Editable || answer != null && !(answer is Object) || !ReferenceEquals(picked, null) && !declared.IsInstanceOfType(picked))
            {
                return;
            }

            if (node.Kind == PropertyKind.Reflected)
            {
                object[] values = node.State.ReflectedValues;
                Object value = values != null && values.Length > 0 ? values[0] as Object : null;
                if (node.State.IsMixed || picked != value)
                {
                    ReflectedWriter.Enqueue(node, -1, picked);
                }

                return;
            }

            if (SerializedPick.Write(node.SerializedProperty, declared, picked) == SerializedPick.Result.Written)
            {
                ValueChangeTracker.MarkChanged(node);
            }
        }

        private void Open(QuetzProperty node, Rect field, Type declared)
        {
            AssetCandidate[] candidates = AssetCandidates.For(declared);
            Object current = null;
            int last = node.Tree.Targets.Length - 1;
            if (node.Kind == PropertyKind.Reflected)
            {
                object[] values = node.State.ReflectedValues;
                current = values != null && last >= 0 && last < values.Length ? values[last] as Object : null;
            }
            else if (PropertyPathWalker.TryGetValue(node, Math.Max(0, last), out object value))
            {
                current = value as Object;
            }

            int highlighted = -1;
            for (int i = 0; i < candidates.Length && !ReferenceEquals(current, null); i++)
            {
                if (candidates[i].Asset == current)
                {
                    highlighted = i;
                    break;
                }
            }

            SelectorRow[] rows = flat ? FlatRows(candidates) : TreeRows(candidates);
            EditorWindow window = EditorWindow.focusedWindow ?? EditorWindow.mouseOverWindow;
            QuetzPropertyTree tree = node.Tree;
            string path = node.Path;
            SelectorPopup.Show(field, field.width, rows, highlighted, true, item => PopupAnswer.Send(window, tree, path, candidates[item].Asset));
        }

        private static SelectorRow[] FlatRows(AssetCandidate[] candidates)
        {
            SelectorRow[] rows = new SelectorRow[candidates.Length];
            for (int i = 0; i < candidates.Length; i++)
            {
                rows[i] = new SelectorRow(candidates[i].Path, candidates[i].Path, AssetPreview.GetMiniThumbnail(candidates[i].Asset), 0, i);
            }

            return rows;
        }

        /// <summary>The candidates under their folders (headings), each file's sub-assets one level below it; a search matches full paths.</summary>
        private static SelectorRow[] TreeRows(AssetCandidate[] candidates)
        {
            List<SelectorRow> rows = new List<SelectorRow>();
            List<string> open = new List<string>();
            string lastFile = null;
            for (int i = 0; i < candidates.Length; i++)
            {
                AssetCandidate candidate = candidates[i];
                string[] segments = candidate.File.Split('/');
                int folders = segments.Length - 1;
                int same = 0;
                while (same < open.Count && same < folders && string.Equals(open[same], segments[same], StringComparison.Ordinal))
                {
                    same++;
                }

                open.RemoveRange(same, open.Count - same);
                for (int depth = same; depth < folders; depth++)
                {
                    open.Add(segments[depth]);
                    rows.Add(new SelectorRow(segments[depth], segments[depth], null, depth, -1));
                    lastFile = null;
                }

                Texture icon = AssetPreview.GetMiniThumbnail(candidate.Asset);
                string name = candidate.Asset != null ? candidate.Asset.name : segments[folders];
                if (!candidate.IsSubAsset)
                {
                    rows.Add(new SelectorRow(name, candidate.Path, icon, folders, i));
                    lastFile = candidate.File;
                    continue;
                }

                if (!string.Equals(lastFile, candidate.File, StringComparison.Ordinal))
                {
                    rows.Add(new SelectorRow(segments[folders], candidate.File, null, folders, -1));
                    lastFile = candidate.File;
                }

                rows.Add(new SelectorRow(name, candidate.Path, icon, folders + 1, i));
            }

            return rows.ToArray();
        }

        /// <summary>The selector button's look: a copy of the skin's label, made again when the editor theme changes.</summary>
        private static GUIStyle ButtonStyle()
        {
            if (buttonStyle == null || stylesForProSkin != EditorGUIUtility.isProSkin)
            {
                stylesForProSkin = EditorGUIUtility.isProSkin;
                buttonStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
            }

            return buttonStyle;
        }
    }
}