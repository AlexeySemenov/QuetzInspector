using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// Quetz's own context-menu items (Decisions.md, Q33), appended to Unity's property menu through EditorApplication.contextualPropertyMenu,
    /// which Unity calls from EndProperty on a context click (Spikes.md, SP1). A list header registers its node while a context click is drawn
    /// (no cost on other events); the hook matches the menu's property by SerializedObject and path. A list header gets Set Collection Size (a
    /// small window with a size field), Paste Element while Quetz's clipboard holds an element that fits (K35), a separator and Clear Collection;
    /// a managed reference's Change Type is ManagedReferenceMenu's. On a row, Unity's Copy also copies the element into Quetz's clipboard (a row
    /// without Unity's Copy gets Quetz's own), and a context click on a row outside its element's controls opens the element's own menu. On the
    /// rows of a list whose structure belongs to the project (K28) Unity's Duplicate and Delete Array Element
    /// items are removed: the project's own functions add and remove its elements (D23). With GUI disabled Unity does not call the hook (SP1), so
    /// a header drawn disabled (ReadOnly, a false EnableIf) shows its context menu itself, as Odin does: Unity's items as Unity builds them under
    /// the disabled GUI, then Quetz's own, every one disabled. The recorder writes the same items through MenuItems, for the first drawn list
    /// header and row of a type.
    /// </summary>
    internal static class PropertyMenuHook
    {
        private const string DuplicateItem = "Duplicate Array Element";
        private const string DeleteItem = "Delete Array Element";
        private const string CopyItem = "Copy";
        private const string ElementStep = ".Array.data[";
        private const BindingFlags ItemFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly List<Registration> registered = new List<Registration>();
        private static readonly FieldInfo menuItems = typeof(GenericMenu).GetField("m_MenuItems", BindingFlags.Instance | BindingFlags.NonPublic);
        private static bool subscribed;
        private static MethodInfo fillUnityItems;
        private static bool fillLookedUp;

        /// <summary>Registers the list <paramref name="node"/> for a context click drawn now; a no-op on any other event.</summary>
        public static Scope Track(QuetzProperty node, Rect rect)
        {
            Event current = Event.current;
            if (current == null || current.type != EventType.ContextClick || node?.SerializedProperty == null)
            {
                return default;
            }

            if (!subscribed)
            {
                subscribed = true;
                EditorApplication.contextualPropertyMenu += OnPropertyMenu;
            }

            registered.Add(new Registration(node, GUIUtility.GUIToScreenRect(rect)));
            return new Scope(registered.Count);
        }

        /// <summary>
        /// The list roles of the golden master for a tree not captured yet for its type: the first drawn list header in preorder and that list's
        /// first row when drawn, with Quetz's own items (MenuItems). A table's rows give no row role: Odin's recorder sees no drawn row in a
        /// table (Decisions.md, L26).
        /// </summary>
        public static void RecordListRoles(QuetzPropertyTree tree, GoldenMasterEntry entry, HashSet<string> capturedRoles)
        {
            QuetzProperty list = FindFirstList(tree.RootProperties);
            if (list == null)
            {
                return;
            }

            if (capturedRoles.Add(GoldenMasterKinds.MenuListHeader))
            {
                entry.contextMenus.Add(new GoldenMasterContextMenu { role = GoldenMasterKinds.MenuListHeader, path = list.Path, items = MenuItems.ListHeaderRecord(list) });
            }

            List<QuetzProperty> rows = list.BuiltChildren;
            bool table = list.List?.Settings?.IsTable == true;
            if (!table && rows != null && rows.Count > 0 && rows[0].State.DrawCount > 0 && capturedRoles.Add(GoldenMasterKinds.MenuListRow))
            {
                entry.contextMenus.Add(new GoldenMasterContextMenu { role = GoldenMasterKinds.MenuListRow, path = rows[0].Path, items = MenuItems.RowRecord(rows[0]) });
            }
        }

        /// <summary>
        /// A context click on <paramref name="node"/>'s header <paramref name="rect"/> while the GUI is disabled: shows Unity's items and Quetz's
        /// own, disabled, and ends the click, so the header's EndProperty shows nothing more. Called inside the header's property scope, after its
        /// controls. A disabled GUI reads a context click as Ignore; its raw type is read.
        /// </summary>
        public static void ShowDisabled(QuetzProperty node, Rect rect)
        {
            Event current = Event.current;
            if (GUI.enabled || current == null || current.rawType != EventType.ContextClick || !rect.Contains(current.mousePosition))
            {
                return;
            }

            GenericMenu menu = DisabledMenu(node);
            if (menu == null || menu.GetItemCount() == 0)
            {
                return;
            }

            current.Use();
            menu.ShowAsContext();
        }

        /// <summary>
        /// After row <paramref name="row"/> of <paramref name="list"/> drew, inside the rows' registration: a context click on the row (its rect of
        /// the last Repaint) that none of its element's controls took opens Unity's property menu of the element, built by Unity's own builder,
        /// which runs the hooks (Quetz's Copy, D23's removals), as a row whose element has a property scope of its own shows it (Decisions.md,
        /// K35). A flat composite row, which has none, is copied this way.
        /// </summary>
        public static void ShowRowMenu(QuetzProperty list, int row)
        {
            Event current = Event.current;
            if (current == null || current.type != EventType.ContextClick)
            {
                return;
            }

            ListInfo info = list.List;
            if (row >= info.RowCount || row >= info.RowRects.Length || !info.RowRects[row].Contains(current.mousePosition))
            {
                return;
            }

            int index = info.Rows[row];
            IReadOnlyList<QuetzProperty> elements = list.Children;
            if (index >= elements.Count || list.Tree.IsDisposed)
            {
                return;
            }

            GenericMenu menu = UnityItems(elements[index].SerializedProperty, "row-menu", "the context menu of a list row");
            if (menu == null || menu.GetItemCount() == 0)
            {
                return;
            }

            current.Use();
            menu.ShowAsContext();
        }

        /// <summary>
        /// The menu of a header drawn with the GUI disabled: Unity's items for the node's property, built by Unity under the disabled GUI (no
        /// hook runs), then the list items or Change Type, disabled. Null when Unity's builder is not found: Unity then shows its own items.
        /// </summary>
        internal static GenericMenu DisabledMenu(QuetzProperty node)
        {
            if (node == null || node.Tree.IsDisposed)
            {
                return null;
            }

            GenericMenu menu = UnityItems(node.SerializedProperty, "disabled-menu", "the context menu of a disabled header");
            if (menu == null)
            {
                return null;
            }

            if (node.Kind == PropertyKind.List)
            {
                MenuItems.AppendListHeader(menu, node, null, null, null);
            }
            else if (node.Kind == PropertyKind.ManagedReference)
            {
                MenuItems.AppendManagedReference(menu, node, null);
            }

            return menu;
        }

        /// <summary>
        /// Unity's property menu of <paramref name="property"/> as its own builder makes it: under a disabled GUI with no hook, else with the hooks.
        /// Null when the builder is not found or fails (logged once under <paramref name="key"/>).
        /// </summary>
        private static GenericMenu UnityItems(SerializedProperty property, string key, string what)
        {
            MethodInfo fill = FillUnityItems();
            if (property == null || fill == null)
            {
                return null;
            }

            try
            {
                object[] arguments = new object[fill.GetParameters().Length];
                arguments[0] = property;
                arguments[2] = new GenericMenu();
                return fill.Invoke(null, arguments) as GenericMenu ?? (GenericMenu)arguments[2];
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                InvokeGuard.LogOnce(key, what + " could not be built (" + InvokeGuard.Describe(exception) + ").");
                return null;
            }
        }

        /// <summary>
        /// Unity's EditorGUI.FillPropertyContextMenu(property, linkedProperty, menu[, element]), the builder its EndProperty uses; it reads
        /// GUI.enabled itself and calls no hook while it is false. Looked up once.
        /// </summary>
        private static MethodInfo FillUnityItems()
        {
            if (fillLookedUp)
            {
                return fillUnityItems;
            }

            fillLookedUp = true;
            foreach (MethodInfo method in typeof(EditorGUI).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (method.Name != "FillPropertyContextMenu" || method.ReturnType != typeof(GenericMenu))
                {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length < 3 || parameters[0].ParameterType != typeof(SerializedProperty) || parameters[1].ParameterType != typeof(SerializedProperty) ||
                    parameters[2].ParameterType != typeof(GenericMenu))
                {
                    continue;
                }

                bool rest = true;
                for (int i = 3; i < parameters.Length; i++)
                {
                    rest &= parameters[i].IsOptional && !parameters[i].ParameterType.IsValueType;
                }

                if (rest)
                {
                    fillUnityItems = method;
                    break;
                }
            }

            if (fillUnityItems == null)
            {
                InvokeGuard.LogOnce("disabled-menu-builder", "Unity's property menu builder was not found; a disabled header shows Unity's items only.");
            }

            return fillUnityItems;
        }

        private static QuetzProperty FindFirstList(IReadOnlyList<QuetzProperty> nodes)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                QuetzProperty node = nodes[i];
                if (node.State.DrawCount == 0)
                {
                    continue;
                }

                if (node.RecordKind == GoldenMasterKinds.List)
                {
                    return node;
                }

                List<QuetzProperty> children = node.BuiltChildren;
                if (children == null || node.Kind == PropertyKind.InlineEditor)
                {
                    continue;
                }

                QuetzProperty found = FindFirstList(children);
                if (found != null)
                {
                    return found;
                }
            }

            return null;
        }

        private static void OnPropertyMenu(GenericMenu menu, SerializedProperty property)
        {
            if (property == null || registered.Count == 0)
            {
                return;
            }

            string path = property.propertyPath;
            for (int i = registered.Count - 1; i >= 0; i--)
            {
                Registration registration = registered[i];
                QuetzProperty node = registration.Node;
                SerializedProperty own = node.SerializedProperty;
                if (own == null || node.Tree.IsDisposed || !ReferenceEquals(own.serializedObject, property.serializedObject))
                {
                    continue;
                }

                string ownPath = own.propertyPath;
                if (string.Equals(path, ownPath, StringComparison.Ordinal))
                {
                    AppendOwnItems(menu, registration);
                    return;
                }

                if (node.Kind == PropertyKind.List && path.StartsWith(ownPath + ElementStep, StringComparison.Ordinal))
                {
                    if (MenuItems.IsProjectOwned(node))
                    {
                        RemoveArrayElementItems(menu);
                    }

                    if (IsIndexStep(path, ownPath.Length + ElementStep.Length))
                    {
                        CopyIntoClipboard(menu, node, path);
                    }

                    return;
                }
            }
        }

        private static void AppendOwnItems(GenericMenu menu, Registration registration)
        {
            QuetzProperty node = registration.Node;
            if (node.Kind != PropertyKind.List)
            {
                return;
            }

            Rect screen = registration.ScreenRect;
            MenuItems.AppendListHeader(menu, node, () => ListSizeWindow.Open(screen, node), () => ListOperations.Request(node, new ListOp(ListOpKind.Paste)),
                () => ListOperations.Request(node, new ListOp(ListOpKind.Clear)));
        }

        /// <summary>Whether <paramref name="path"/> ends, from <paramref name="start"/>, with an index and the closing bracket: an element itself.</summary>
        private static bool IsIndexStep(string path, int start)
        {
            int end = path.Length - 1;
            if (end <= start || path[end] != ']')
            {
                return false;
            }

            for (int i = start; i < end; i++)
            {
                if (path[i] < '0' || path[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Unity's Copy on a row also copies the element of target 0 into Quetz's clipboard for Paste Element (Decisions.md, K35), after Unity's
        /// own copy wrote the system copy buffer. A row whose menu has no Copy of Unity's gets Quetz's own; a disabled Copy stays as it is. Nothing
        /// changes when Unity's menu layout is not readable.
        /// </summary>
        private static void CopyIntoClipboard(GenericMenu menu, QuetzProperty list, string elementPath)
        {
            Object[] targets = list.Tree.Targets;
            Type elementType = list.List?.ElementType;
            if (menuItems == null || !(menuItems.GetValue(menu) is IList items) || targets.Length == 0 || targets[0] == null || elementType == null)
            {
                return;
            }

            Object target = targets[0];
            for (int i = 0; i < items.Count; i++)
            {
                object item = items[i];
                Type itemType = item?.GetType();
                if (itemType == null || !(itemType.GetField("content", ItemFields)?.GetValue(item) is GUIContent content) || content.text != CopyItem)
                {
                    continue;
                }

                FieldInfo plain = itemType.GetField("func", ItemFields);
                FieldInfo withData = itemType.GetField("func2", ItemFields);
                if (plain?.GetValue(item) is GenericMenu.MenuFunction unityCopy)
                {
                    plain.SetValue(item, (GenericMenu.MenuFunction)(() =>
                    {
                        unityCopy();
                        ListClipboard.Copy(target, elementPath, elementType);
                    }));
                }
                else if (withData?.GetValue(item) is GenericMenu.MenuFunction2 unityCopyWithData)
                {
                    withData.SetValue(item, (GenericMenu.MenuFunction2)(data =>
                    {
                        unityCopyWithData(data);
                        ListClipboard.Copy(target, elementPath, elementType);
                    }));
                }

                return;
            }

            if (menu.GetItemCount() > 0)
            {
                menu.AddSeparator(string.Empty);
            }

            menu.AddItem(new GUIContent(CopyItem), false, () => ListClipboard.Copy(target, elementPath, elementType));
        }

        /// <summary>Removes Unity's Duplicate and Delete Array Element items; leaves the menu as it is when Unity's menu layout is not readable.</summary>
        private static void RemoveArrayElementItems(GenericMenu menu)
        {
            if (menuItems == null || !(menuItems.GetValue(menu) is IList items))
            {
                return;
            }

            for (int i = items.Count - 1; i >= 0; i--)
            {
                object item = items[i];
                string text = item?.GetType().GetField("content", ItemFields)?.GetValue(item) is GUIContent content ? content.text : null;
                if (text == DuplicateItem || text == DeleteItem)
                {
                    items.RemoveAt(i);
                }
            }
        }

        /// <summary>A node drawn on the current context click, with its header's screen rect for the Set Collection Size window.</summary>
        private readonly struct Registration
        {
            public readonly QuetzProperty Node;
            public readonly Rect ScreenRect;

            public Registration(QuetzProperty node, Rect screenRect)
            {
                Node = node;
                ScreenRect = screenRect;
            }
        }

        /// <summary>Ends a registration; restores the registrations to the count before it, also while an ExitGUIException unwinds.</summary>
        internal readonly struct Scope : IDisposable
        {
            private readonly int count;

            public Scope(int count)
            {
                this.count = count;
            }

            public void Dispose()
            {
                if (count > 0 && registered.Count >= count)
                {
                    registered.RemoveRange(count - 1, registered.Count - count + 1);
                }
            }
        }
    }
}