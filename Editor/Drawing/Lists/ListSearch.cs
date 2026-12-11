using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>The search text of each element of a Searchable list and the elements the current query matches, kept per list node.</summary>
    internal sealed class ListSearchBlobs
    {
        /// <summary>The query, the children and the dirty fingerprint the blobs and matches were made for.</summary>
        public string Query;

        public List<QuetzProperty> Children;

        public long Fingerprint = long.MinValue;

        public string[] Blobs = new string[0];

        /// <summary>The matching element indices, in order; the first <see cref="MatchCount"/> are valid.</summary>
        public int[] Matches = new int[0];

        public int MatchCount;

        /// <summary>The rows the matches were taken from: the rows every target has.</summary>
        public int Rows;
    }

    /// <summary>
    /// Searchable lists (Decisions.md, Q32, K31): a search field in the header between the title and the item count. A query matches an element
    /// as a fuzzy subsequence of its search text, a lowercase query letter matching either case and an uppercase one only at the start of a
    /// word. The search text holds the element's values recursively (numbers included), its member names and its type's full name; an
    /// inline-editor element of any mode is searched by its object's name only. Texts are rebuilt only when the query or the targets' dirty
    /// fingerprint moves. While filtering, the count reads `n / m Items`, '+' and the drag handles are hidden, and a list with no match loses
    /// its foldout. The query lives in the tree's ListUiState (K34).
    /// </summary>
    internal static class ListSearch
    {
        private const float FieldMinWidth = 60f;
        private const float FieldMaxWidth = 180f;
        private const float FieldHeight = 18f;

        private static readonly GUILayoutOption[] fieldOptions = { GUILayout.MinWidth(FieldMinWidth), GUILayout.MaxWidth(FieldMaxWidth), GUILayout.ExpandWidth(true) };
        private static readonly StringBuilder builder = new StringBuilder();
        private static GUIStyle fieldCell;

        public static bool IsSearchable(QuetzProperty list)
        {
            return list.Member != null && list.Member.HasAttribute<SearchableAttribute>() && !list.List.Settings.IsTable;
        }

        /// <summary>Layout: whether the list is filtering, and which of the first <paramref name="rows"/> elements the query matches.</summary>
        public static void Refresh(QuetzProperty list, List<QuetzProperty> children, int rows)
        {
            ListInfo info = list.List;
            info.Filtering = false;
            info.MatchCount = 0;
            if (!IsSearchable(list))
            {
                return;
            }

            string query = list.Tree.ListUi.Search(list.Path);
            if (query.Length == 0)
            {
                return;
            }

            ListSearchBlobs blobs = info.SearchBlobs ?? (info.SearchBlobs = new ListSearchBlobs());
            long fingerprint = list.Tree.LastFingerprint;
            bool textsStale = !ReferenceEquals(blobs.Children, children) || blobs.Fingerprint != fingerprint;
            if (textsStale)
            {
                Build(children, blobs);
                blobs.Children = children;
                blobs.Fingerprint = fingerprint;
            }

            if (textsStale || !string.Equals(blobs.Query, query, StringComparison.Ordinal) || blobs.Rows != rows)
            {
                blobs.Query = query;
                blobs.Rows = rows;
                Match(blobs, rows, query);
            }

            info.MatchCount = blobs.MatchCount;
            info.Filtering = true;
        }

        /// <summary>The header's search field; a new query starts on page 1.</summary>
        public static void DrawField(QuetzProperty list)
        {
            fieldCell = fieldCell ?? new GUIStyle { margin = new RectOffset(4, 4, 0, 0), stretchWidth = true };
            Rect cell = GUILayoutUtility.GetRect(FieldMinWidth, FieldMaxWidth, ListHeader.Height, ListHeader.Height, fieldCell, fieldOptions);
            Rect field = new Rect(cell.x, cell.y + (ListHeader.Height - FieldHeight) * 0.5f + 1f, cell.width, FieldHeight);
            string query = list.Tree.ListUi.Search(list.Path);
            using (new ForceEnabledScope(true))
            {
                string typed = EditorGUI.TextField(field, query, EditorStyles.toolbarSearchField);
                if (!string.Equals(typed, query, StringComparison.Ordinal))
                {
                    list.Tree.ListUi.SetSearch(list.Path, typed);
                    list.Tree.ListUi.SetPage(list.Path, 0);
                    list.Tree.RequestRepaint();
                }
            }
        }

        /// <summary>
        /// Whether <paramref name="query"/> is a subsequence of <paramref name="text"/>: a lowercase query letter matches either case anywhere, an
        /// uppercase one matches either case at the start of a word only.
        /// </summary>
        public static bool Matches(string text, string query)
        {
            int position = 0;
            for (int q = 0; q < query.Length; q++)
            {
                char wanted = query[q];
                bool wordStartOnly = char.IsUpper(wanted);
                char lower = char.ToLowerInvariant(wanted);
                bool found = false;
                while (position < text.Length)
                {
                    char candidate = text[position];
                    bool atStart = IsWordStart(text, position);
                    position++;
                    if (char.ToLowerInvariant(candidate) == lower && (!wordStartOnly || atStart))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsWordStart(string text, int index)
        {
            if (index == 0)
            {
                return true;
            }

            char previous = text[index - 1];
            char current = text[index];
            if (!char.IsLetterOrDigit(previous))
            {
                return true;
            }

            return char.IsUpper(current) && char.IsLower(previous);
        }

        private static void Match(ListSearchBlobs blobs, int count, string query)
        {
            if (blobs.Matches.Length < count)
            {
                blobs.Matches = new int[count];
            }

            int matched = 0;
            for (int i = 0; i < count && i < blobs.Blobs.Length; i++)
            {
                if (Matches(blobs.Blobs[i], query))
                {
                    blobs.Matches[matched++] = i;
                }
            }

            blobs.MatchCount = matched;
        }

        /// <summary>The search text of every element: values, member names and type names; an inline editor's object name only.</summary>
        private static void Build(List<QuetzProperty> children, ListSearchBlobs blobs)
        {
            if (blobs.Blobs.Length != children.Count)
            {
                blobs.Blobs = new string[children.Count];
            }

            for (int i = 0; i < children.Count; i++)
            {
                QuetzProperty element = children[i];
                builder.Length = 0;
                SerializedProperty property = element.SerializedProperty;
                if (element.Kind == PropertyKind.InlineEditor)
                {
                    Object target = property != null ? property.objectReferenceValue : null;
                    builder.Append(target != null ? target.name : string.Empty);
                }
                else
                {
                    if (PropertyPathWalker.TryGetValue(element, 0, out object value) && value != null && !(value is Object))
                    {
                        builder.Append(value.GetType().FullName).Append(' ');
                    }

                    if (property != null)
                    {
                        AppendProperty(property);
                    }
                }

                blobs.Blobs[i] = builder.ToString();
            }
        }

        /// <summary>The value of <paramref name="property"/> and, for a composite, every visible child's name and value, recursively.</summary>
        private static void AppendProperty(SerializedProperty property)
        {
            AppendValue(property);
            if (!property.hasVisibleChildren || property.propertyType == SerializedPropertyType.String)
            {
                return;
            }

            SerializedProperty iterator = property.Copy();
            SerializedProperty end = property.GetEndProperty();
            if (!iterator.NextVisible(true))
            {
                return;
            }

            do
            {
                if (SerializedProperty.EqualContents(iterator, end))
                {
                    break;
                }

                builder.Append(iterator.displayName).Append(' ');
                AppendValue(iterator);
                if (iterator.propertyType == SerializedPropertyType.ManagedReference && iterator.managedReferenceValue != null)
                {
                    builder.Append(iterator.managedReferenceValue.GetType().FullName).Append(' ');
                }
            }
            while (iterator.NextVisible(true));
        }

        private static void AppendValue(SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    builder.Append(property.longValue.ToString(CultureInfo.InvariantCulture)).Append(' ');
                    return;
                case SerializedPropertyType.Boolean:
                    builder.Append(property.boolValue ? "True" : "False").Append(' ');
                    return;
                case SerializedPropertyType.Float:
                    builder.Append(property.doubleValue.ToString(CultureInfo.InvariantCulture)).Append(' ');
                    return;
                case SerializedPropertyType.String:
                    builder.Append(property.stringValue).Append(' ');
                    return;
                case SerializedPropertyType.Enum:
                    int index = property.enumValueIndex;
                    if (index >= 0 && index < property.enumDisplayNames.Length)
                    {
                        builder.Append(property.enumDisplayNames[index]).Append(' ');
                    }

                    return;
                case SerializedPropertyType.ObjectReference:
                    Object reference = property.objectReferenceValue;
                    if (reference != null)
                    {
                        builder.Append(reference.name).Append(' ');
                    }

                    return;
            }
        }
    }
}