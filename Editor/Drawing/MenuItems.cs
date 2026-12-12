using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values.Lists;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// Quetz's own context-menu items (Decisions.md, Q33), appended to Unity's property menu: on a list header Set Collection Size, Paste Element
    /// while Quetz's clipboard holds an element the list takes (K35), a separator and Clear Collection (disabled while the list is empty); on a
    /// managed reference, as a member or as a list row, Change Type (disabled under
    /// ReadOnly). A list whose structure belongs to the project (a void CustomAddFunction or a CustomRemoveElementFunction, K28) offers Set
    /// Collection Size disabled, named after that function as Odin names it, and Paste Element disabled (D23). Customize Type, Resolve type
    /// conflict and Open in new inspector are
    /// not offered (D7), nor Change Type on a list header or a row's vector presets (D20). A header or reference drawn with the GUI disabled
    /// shows every item of its own disabled (PropertyMenuHook). The recorder writes the same texts, in the form of GenericMenuReader, except Paste
    /// Element: it depends on the clipboard, which neither dumper fixes.
    /// </summary>
    internal static class MenuItems
    {
        public const string SetCollectionSize = "Set Collection Size";
        public const string ClearCollection = "Clear Collection";
        public const string ChangeType = "Change Type";
        public const string PasteElement = "Paste Element";

        private const string RecordSeparator = "---";
        private const string RecordDisabled = " (disabled)";

        private static readonly Dictionary<ListSettings, string> disabledBy = new Dictionary<ListSettings, string>();
        private static readonly GUIContent content = new GUIContent();

        /// <summary>Whether the list's structure belongs to the project: a void CustomAddFunction or a CustomRemoveElementFunction (K28).</summary>
        public static bool IsProjectOwned(QuetzProperty list)
        {
            return DisabledBy(list) != null;
        }

        /// <summary>The header items as the recorder writes them; all disabled when the header was drawn with the GUI disabled.</summary>
        public static string[] ListHeaderRecord(QuetzProperty list)
        {
            string setSize = SetSizeText(list, out bool setSizeEnabled);
            bool drawnEnabled = !DrewDisabled(list.State);
            setSizeEnabled &= drawnEnabled;
            bool clearEnabled = drawnEnabled && HasRows(list);
            return new[] { setSizeEnabled ? setSize : setSize + RecordDisabled, RecordSeparator, clearEnabled ? ClearCollection : ClearCollection + RecordDisabled };
        }

        /// <summary>
        /// A row's items as the recorder writes them: Change Type on a managed-reference element (disabled under ReadOnly or a disabled GUI),
        /// nothing on any other row.
        /// </summary>
        public static string[] RowRecord(QuetzProperty element)
        {
            if (element.Kind != PropertyKind.ManagedReference)
            {
                return Array.Empty<string>();
            }

            return new[] { element.State.Editable && !DrewDisabled(element.State) ? ChangeType : ChangeType + RecordDisabled };
        }

        /// <summary>Whether the node drew with the GUI disabled. A hidden node does not draw, so its recorded GUI state says nothing about its menu.</summary>
        private static bool DrewDisabled(PropertyState state)
        {
            return state.Visible && !state.GuiEnabled;
        }

        /// <summary>
        /// The header items, appended to Unity's menu after a separator; a null action leaves its item disabled. Paste Element follows Set Collection
        /// Size while the clipboard holds an element the list takes, as Odin's does; it is disabled on a list whose structure belongs to the project.
        /// </summary>
        public static void AppendListHeader(GenericMenu menu, QuetzProperty list, GenericMenu.MenuFunction setSize, GenericMenu.MenuFunction paste,
            GenericMenu.MenuFunction clear)
        {
            string text = SetSizeText(list, out bool setSizeEnabled);
            if (menu.GetItemCount() > 0)
            {
                menu.AddSeparator(string.Empty);
            }

            Add(menu, text, setSizeEnabled ? setSize : null);
            if (ListClipboard.CanPaste(list))
            {
                Add(menu, PasteElement, setSizeEnabled ? paste : null);
            }

            menu.AddSeparator(string.Empty);
            Add(menu, ClearCollection, HasRows(list) ? clear : null);
        }

        /// <summary>Change Type on a managed reference, appended to Unity's menu after a separator; disabled under ReadOnly or without an action.</summary>
        public static void AppendManagedReference(GenericMenu menu, QuetzProperty node, GenericMenu.MenuFunction changeType)
        {
            if (menu.GetItemCount() > 0)
            {
                menu.AddSeparator(string.Empty);
            }

            Add(menu, ChangeType, node.State.Editable ? changeType : null);
        }

        /// <summary>Set Collection Size, or its disabled form naming the function that owns the list's structure.</summary>
        public static string SetSizeText(QuetzProperty list, out bool enabled)
        {
            string owner = DisabledBy(list);
            enabled = owner == null;
            return owner == null ? SetCollectionSize : SetCollectionSize + " - disabled by '" + owner + "'";
        }

        private static void Add(GenericMenu menu, string text, GenericMenu.MenuFunction action)
        {
            content.text = text;
            if (action == null)
            {
                menu.AddDisabledItem(new GUIContent(content));
                return;
            }

            menu.AddItem(new GUIContent(content), false, action);
        }

        private static bool HasRows(QuetzProperty list)
        {
            SerializedProperty property = list.SerializedProperty;
            return property != null && property.isArray && property.arraySize > 0;
        }

        /// <summary>"&lt;return type&gt; &lt;name&gt;" of the void CustomAddFunction, else of the CustomRemoveElementFunction; null when neither is set.</summary>
        private static string DisabledBy(QuetzProperty list)
        {
            ListSettings settings = list.List?.Settings;
            if (settings == null || (string.IsNullOrEmpty(settings.CustomAddFunction) && string.IsNullOrEmpty(settings.CustomRemoveElementFunction)))
            {
                return null;
            }

            if (disabledBy.TryGetValue(settings, out string text))
            {
                return text;
            }

            Type owner = list.Member?.Member?.DeclaringType;
            MethodInfo add = First(owner, settings.CustomAddFunction);
            MethodInfo remove = First(owner, settings.CustomRemoveElementFunction);
            if (add != null && add.ReturnType == typeof(void))
            {
                text = Describe(add);
            }
            else if (remove != null)
            {
                text = Describe(remove);
            }
            else if (!string.IsNullOrEmpty(settings.CustomRemoveElementFunction))
            {
                text = "void " + settings.CustomRemoveElementFunction;
            }

            disabledBy.Add(settings, text);
            return text;
        }

        private static MethodInfo First(Type owner, string name)
        {
            MethodInfo[] found = MemberResolver.FindMethods(owner, name);
            return found.Length > 0 ? found[0] : null;
        }

        private static string Describe(MethodInfo method)
        {
            string returns = method.ReturnType == typeof(void) ? "void" : method.ReturnType.Name;
            return returns + " " + method.Name;
        }
    }
}