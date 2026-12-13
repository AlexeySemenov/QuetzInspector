using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.Drawing.Tables;
using PD.QuetzInspector.Editor.Popups;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// The parts of a list header a drawer asks for: a table's header has no paging and no search field, has the toggle that draws it as a list
    /// (Decisions.md, K36), and is Flush: its table's block carries the margins, so the header row has none of its own.
    /// </summary>
    [Flags]
    internal enum ListHeaderParts
    {
        None = 0,
        Foldout = 1,
        Search = 2,
        Count = 4,
        TitleBar = 8,
        Paging = 16,
        Add = 32,
        Flush = 64,
        TableToggle = 128,
        All = Foldout | Search | Count | TitleBar | Paging | Add
    }

    /// <summary>
    /// A list's 22 px header (Decisions.md, L20), one GUILayout row under Unity's property scope for the list (prefab bold, Unity's property
    /// menu with Quetz's items, PropertyMenuHook): the foldout and title (no foldout while no row is shared by all targets, while a query
    /// matches nothing, or under ShowFoldout = false; the foldout stays clickable when the list is disabled, D4), a Searchable list's search
    /// field, the item count (`N items`, `a / b items` for lengths that differ between the targets, Q34, `n / m Items` while filtering, Q32,
    /// `Empty`), the page controls and the expand-all toggle, the project's OnTitleBarGUI in the header's row, and '+' when the list is editable,
    /// does not hide it and is not filtering. At indent level k the header's box starts 15k px in. The header row has a field row's right
    /// margin, its left margin at indent 0 and none deeper (L27), 2 px above it, and 2 px below it unless the rows follow directly; a Flush header
    /// has no margins (its block has them). OnTitleBarGUI runs on target
    /// 0's owner inside InvokeGuard and the project-callback scope, so an entry it adds is rebuilt without running the list's handlers (K26).
    /// '+' asks ListOperations for an Add; on a [SerializeReference] list without a custom add it opens the type picker first and adds only on
    /// a pick (Q13), unless AddCopiesLastElement copies each target's last element (Q14). The header's own fields (search, page, the project's
    /// title bar) are never drawn as mixed, whatever BeginProperty says about the list's elements, and while one of them has the keyboard focus
    /// the commands Duplicate, Delete, SoftDelete, Copy and Paste do nothing to the list, as on a row (Q15, RowCommands); a text field being
    /// edited keeps its own Copy, Paste and Delete. A context click on a header drawn with the GUI disabled shows Quetz's items disabled
    /// (PropertyMenuHook).
    /// </summary>
    internal static class ListHeader
    {
        public const float Height = 22f;
        private const float AddWidth = 22f;
        private const float FoldoutInset = 4f;
        private const float LabelInset = 4f;
        private const float LineHeight = 18f;

        private static readonly GUILayoutOption[] headerOptions = { GUILayout.Height(Height), GUILayout.ExpandWidth(true) };
        private static readonly GUILayoutOption[] titleOptions = { GUILayout.ExpandWidth(true), GUILayout.Height(Height) };
        private static readonly GUILayoutOption[] addOptions = { GUILayout.Width(AddWidth), GUILayout.Height(Height) };

        /// <summary>The indent in front of a nested list's title: without it the empty style stretches and takes half of the title.</summary>
        private static readonly GUILayoutOption[] indentOptions = { GUILayout.ExpandWidth(false) };

        private static readonly GUILayoutOption[] noOptions = new GUILayoutOption[0];
        private static readonly SkinIcon plusIcon = new SkinIcon("Toolbar Plus");
        private static readonly GUIContent plusContent = new GUIContent();
        private static readonly GUIContent countContent = new GUIContent();
        private static readonly List<string> itemTexts = new List<string>();
        private static readonly Dictionary<long, string> rangeTexts = new Dictionary<long, string>();
        private static readonly Dictionary<long, string> filterTexts = new Dictionary<long, string>();
        private static readonly Color darkBorder = new Color(0.133f, 0.133f, 0.133f, 1f);
        private static readonly Color lightBorder = new Color(0.6f, 0.6f, 0.6f, 1f);
        private static readonly GUIStyle[] headerStyles = new GUIStyle[5];

        private static GUIStyle countStyle;
        private static GUIStyle addStyle;
        private static bool stylesProSkin;

        /// <summary>Draws the header with a margin below it, for a list whose rows do not follow; returns its box (valid on Repaint and after Layout).</summary>
        public static Rect Draw(QuetzProperty list, GUIContent label, ListHeaderParts parts)
        {
            return Draw(list, label, parts, false);
        }

        /// <summary>Draws the header; <paramref name="bodyFollows"/>: the rows are drawn right below it, with no margin between.</summary>
        public static Rect Draw(QuetzProperty list, GUIContent label, ListHeaderParts parts, bool bodyFollows)
        {
            EnsureStyles();
            ListInfo info = list.List;
            ListSettings settings = info.Settings;
            PropertyState state = list.State;
            SerializedProperty property = list.SerializedProperty;
            int indent = HeldIndentScope.ListDepth(EditorGUI.indentLevel);
            float inset = indent * ListRows.IndentWidth;
            using (HorizontalBlock block = HorizontalBlock.Begin(HeaderStyle(indent == 0, bodyFollows, (parts & ListHeaderParts.Flush) != 0), headerOptions))
            {
                Rect group = block.Rect;
                Rect rect = new Rect(group.x + inset, group.y, Mathf.Max(0f, group.width - inset), group.height);
                if (inset > 0f)
                {
                    GUILayoutUtility.GetRect(inset, inset, 0f, 0f, indentOptions);
                }

                if (Event.current.type == EventType.Repaint)
                {
                    DrawBorder(rect);
                    info.HeaderRect = rect;
                }

                // Q15: before the list's property scope can act on a command aimed at the header's fields; the bounds are the previous event's.
                RowCommands.Before(info.HeaderFirstControl, info.HeaderLastControl);
                EventType beforeFields = Event.current.type;
                int firstControl;
                int lastControl;
                using (IndentScope.Set(0))
                using (PropertyMenuHook.Track(list, rect))
                using (PropertyScope scope = new PropertyScope(rect, label ?? GUIContent.none, property))
                {
                    DrawTitle(list, settings, scope.Label, (parts & ListHeaderParts.Foldout) != 0);
                    firstControl = GUIUtility.GetControlID(FocusType.Passive);

                    // BeginProperty shows a list whose elements differ between the targets as mixed; the header's own fields are not its value.
                    using (new MixedValueScope(false))
                    {
                        if ((parts & ListHeaderParts.Search) != 0 && ListSearch.IsSearchable(list))
                        {
                            ListSearch.DrawField(list);
                        }

                        if ((parts & ListHeaderParts.Count) != 0 && settings.ShowItemCount)
                        {
                            countContent.text = CountText(list);
                            GUILayout.Label(countContent, countStyle, noOptions);
                        }

                        if ((parts & ListHeaderParts.Paging) != 0 && ListPaging.ShowsControls(list, ListDrawer.IsOpen(list)))
                        {
                            ListPaging.DrawControls(list);
                        }

                        if ((parts & ListHeaderParts.TitleBar) != 0 && !string.IsNullOrEmpty(settings.OnTitleBarGUI))
                        {
                            DrawTitleBar(list, settings.OnTitleBarGUI);
                        }

                        if ((parts & ListHeaderParts.TableToggle) != 0)
                        {
                            TableListDrawer.DrawToggle(list);
                        }

                        if ((parts & ListHeaderParts.Add) != 0 && settings.AddVisible(state.OwnEnabled && state.Editable) && !info.Filtering)
                        {
                            plusContent.image = plusIcon.Image;
                            if (GUILayout.Button(plusContent, addStyle, addOptions))
                            {
                                Add(list, rect);
                            }
                        }
                    }

                    lastControl = GUIUtility.GetControlID(FocusType.Passive);
                    PropertyMenuHook.ShowDisabled(list, rect);
                }

                RowCommands.After(beforeFields, firstControl, lastControl);
                info.HeaderFirstControl = firstControl;
                info.HeaderLastControl = lastControl;
                return rect;
            }
        }

        /// <summary>
        /// The rows every target has: the smallest length over the targets. Unity's arraySize over several targets is not always the smallest (a
        /// List&lt;T&gt; reports target 0's), so lengths that differ are read per target.
        /// </summary>
        public static int SharedRows(QuetzProperty list)
        {
            SerializedProperty property = list.SerializedProperty;
            if (property == null || !property.isArray)
            {
                return 0;
            }

            int size = property.arraySize;
            int targets = list.Tree.Targets.Length;
            SerializedProperty sizeProperty = list.List?.SizeProperty;
            if (targets < 2 || sizeProperty == null || !sizeProperty.hasMultipleDifferentValues)
            {
                return size;
            }

            for (int i = 0; i < targets; i++)
            {
                size = Math.Min(size, Math.Max(0, ListInfo.LiveCount(list, i)));
            }

            return size;
        }

        /// <summary>
        /// '+': a picked type for a [SerializeReference] list without a custom add, a default (or the project's add) otherwise. With
        /// AddCopiesLastElement, a [SerializeReference] list whose targets all have a last element appends a deep copy of each target's own last
        /// element instead, with no picker (Q14); an empty one still opens it.
        /// </summary>
        public static void Add(QuetzProperty list, Rect activator)
        {
            ListSettings settings = list.List.Settings;
            if (IsReferenceList(list) && string.IsNullOrEmpty(settings.CustomAddFunction) && !(settings.AddCopiesLastElement && SharedRows(list) > 0))
            {
                TypePicker.Open(activator, list, type => ListOperations.Request(list, new ListOp(ListOpKind.AddManaged, managed: type)));
                return;
            }

            ListOperations.Request(list, new ListOp(ListOpKind.Add));
        }

        private static void DrawTitle(QuetzProperty list, ListSettings settings, GUIContent label, bool foldoutPart)
        {
            Rect title = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, titleOptions);
            Rect line = new Rect(title.x + FoldoutInset, title.y + (Height - LineHeight) * 0.5f, Mathf.Max(0f, title.width - FoldoutInset), LineHeight);
            bool expanded = list.State.Expanded;
            ListInfo info = list.List;
            bool anyRow = SharedRows(list) > 0 && !(info.Filtering && info.MatchCount == 0);
            if (foldoutPart && settings.ShowFoldout && anyRow)
            {
                // Clickable also when the list is disabled (Decisions.md, D4).
                using (new ForceEnabledScope(true))
                using (new HierarchyModeScope(false))
                {
                    bool next = EditorGUI.Foldout(line, expanded, label, true);
                    if (next != expanded)
                    {
                        PropertyState.SetExpanded(list, next);
                    }
                }

                return;
            }

            line.x += LabelInset - FoldoutInset;
            EditorGUI.LabelField(line, label);
        }

        /// <summary>
        /// The project's controls go straight into the header's row, between the count and '+': a group of their own would take a share of the
        /// title's stretch and move them off the header's right end.
        /// </summary>
        private static void DrawTitleBar(QuetzProperty list, string name)
        {
            using (ProjectCallbackScope.Enter(list.Tree))
            {
                ListFunctions.DrawTitleBar(list, name);
            }
        }

        /// <summary>
        /// `N items`, `a / b items` while the lengths differ between the targets (Q34), `n / m Items` while a query filters (Q32), `Empty` without
        /// a row; cached per number.
        /// </summary>
        private static string CountText(QuetzProperty list)
        {
            int shared = SharedRows(list);
            ListInfo info = list.List;
            if (info.Filtering)
            {
                return PairText(filterTexts, info.MatchCount, shared, " Items");
            }

            if (list.State.IsMixed)
            {
                int longest = shared;
                int targets = list.Tree.Targets.Length;
                for (int i = 0; i < targets; i++)
                {
                    longest = Math.Max(longest, ListInfo.LiveCount(list, i));
                }

                return PairText(rangeTexts, shared, longest, " items");
            }

            if (shared == 0)
            {
                return "Empty";
            }

            while (itemTexts.Count <= shared)
            {
                itemTexts.Add(itemTexts.Count.ToString(CultureInfo.InvariantCulture) + " items");
            }

            return itemTexts[shared];
        }

        private static string PairText(Dictionary<long, string> cache, int first, int second, string suffix)
        {
            long key = ((long)first << 32) | (uint)second;
            if (!cache.TryGetValue(key, out string text))
            {
                text = first.ToString(CultureInfo.InvariantCulture) + " / " + second.ToString(CultureInfo.InvariantCulture) + suffix;
                cache.Add(key, text);
            }

            return text;
        }

        private static bool IsReferenceList(QuetzProperty list)
        {
            return list.Member != null && list.Member.HasAttribute<SerializeReference>();
        }

        /// <summary>
        /// The header row's style: a field row's right margin, its left margin at indent 0 and none deeper; 2 px above, 2 px below unless the rows
        /// follow; none when <paramref name="flush"/>.
        /// </summary>
        private static GUIStyle HeaderStyle(bool leftMargin, bool bodyFollows, bool flush)
        {
            int key = flush ? 4 : (leftMargin ? 2 : 0) + (bodyFollows ? 1 : 0);
            GUIStyle style = headerStyles[key];
            if (style == null)
            {
                style = new GUIStyle
                {
                    margin = flush ? new RectOffset(0, 0, 0, 0) : new RectOffset(leftMargin ? BlockMargins.Field : 0, BlockMargins.Field, 2, bodyFollows ? 0 : 2),
                    padding = new RectOffset(0, 0, 0, 0),
                    stretchWidth = true
                };
                headerStyles[key] = style;
            }

            return style;
        }

        private static void DrawBorder(Rect rect)
        {
            Color color = EditorGUIUtility.isProSkin ? darkBorder : lightBorder;
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, rect.width, 1f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 1f, rect.width, 1f), color);
            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 1f, rect.height), color);
            EditorGUI.DrawRect(new Rect(rect.xMax - 1f, rect.y, 1f, rect.height), color);
        }

        /// <summary>The border colour of the header and the rows' box.</summary>
        public static Color BorderColor => EditorGUIUtility.isProSkin ? darkBorder : lightBorder;

        private static void EnsureStyles()
        {
            if (countStyle != null && stylesProSkin == EditorGUIUtility.isProSkin)
            {
                return;
            }

            stylesProSkin = EditorGUIUtility.isProSkin;
            countStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel)
            {
                alignment = TextAnchor.MiddleRight,
                margin = new RectOffset(0, 4, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                fixedHeight = Height,
                stretchWidth = false
            };
            addStyle = new GUIStyle(EditorStyles.toolbarButton) { margin = new RectOffset(0, 0, 0, 0), fixedHeight = Height };
        }
    }
}