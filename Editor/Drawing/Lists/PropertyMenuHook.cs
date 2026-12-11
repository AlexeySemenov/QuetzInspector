using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lists
{
    /// <summary>
    /// Quetz's own context-menu items (Decisions.md, Q33), appended to Unity's property menu through EditorApplication.contextualPropertyMenu,
    /// which Unity calls from EndProperty on a context click (Spikes.md, SP1). A list header registers its node while a context click is drawn
    /// (no cost on other events); the hook matches the menu's property by SerializedObject and path. A list header gets Set Collection Size (a
    /// small window with a size field), a separator and Clear Collection; a managed reference's Change Type is ManagedReferenceMenu's. On the rows of a list whose structure belongs to the project (K28) Unity's Duplicate and Delete Array Element
    /// items are removed: the project's own functions add and remove its elements (D23). With GUI disabled Unity does not call the hook, so a
    /// read-only or disabled header shows Unity's items only. The recorder writes the same items through MenuItems, for the first drawn list
    /// header and row of a type.
    /// </summary>
    internal static class PropertyMenuHook
    {
        private const string DuplicateItem = "Duplicate Array Element";
        private const string DeleteItem = "Delete Array Element";
        private const BindingFlags ItemFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly List<Registration> registered = new List<Registration>();
        private static readonly FieldInfo menuItems = typeof(GenericMenu).GetField("m_MenuItems", BindingFlags.Instance | BindingFlags.NonPublic);
        private static bool subscribed;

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
        /// first row when drawn, with Quetz's own items (MenuItems).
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
            if (rows != null && rows.Count > 0 && rows[0].State.DrawCount > 0 && capturedRoles.Add(GoldenMasterKinds.MenuListRow))
            {
                entry.contextMenus.Add(new GoldenMasterContextMenu { role = GoldenMasterKinds.MenuListRow, path = rows[0].Path, items = MenuItems.RowRecord(rows[0]) });
            }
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

                if (node.Kind == PropertyKind.List && path.StartsWith(ownPath + ".Array.data[", StringComparison.Ordinal))
                {
                    if (MenuItems.IsProjectOwned(node))
                    {
                        RemoveArrayElementItems(menu);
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
            MenuItems.AppendListHeader(menu, node, () => ListSizeWindow.Open(screen, node), () => ListOperations.Request(node, new ListOp(ListOpKind.Clear)));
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