using System.Collections.Generic;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Tree;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// A list member's settings: its ListDrawerSettings or TableList over ListDefaults (Decisions.md, Q12), each value the attribute sets
    /// explicitly (its HasValue flags) taking precedence. Cached per member for the domain. A table pages only when tables page by default; a
    /// table and a list that is not editable (ReadOnly, a false EnableIf or DisableIf) are not draggable. The golden-master list fields are
    /// derived here as Odin's recorder derives them (OdinBridge/OdinPropertyRecorder.cs, DescribeList).
    /// </summary>
    internal sealed class ListSettings
    {
        private static readonly Dictionary<MemberEntry, ListSettings> cache = new Dictionary<MemberEntry, ListSettings>();
        private static readonly ListSettings plain = new ListSettings(null, false);

        private ListSettings(ListDrawerSettingsAttribute attribute, bool isTable)
        {
            IsTable = isTable;
            if (isTable)
            {
                ShowPaging = ListDefaults.ShowPagingInTables;
                PageSize = ListDefaults.NumberOfItemsPerPage;
                DraggableItems = false;
                ShowFoldout = true;
                DefaultExpanded = ListDefaults.OpenListsByDefault;
                ShowIndexLabels = false;
                return;
            }

            ShowPaging = attribute != null && attribute.PagingHasValue ? attribute.ShowPaging : ListDefaults.ShowPaging;
            PageSize = attribute != null && attribute.NumberOfItemsPerPageHasValue ? attribute.NumberOfItemsPerPage : ListDefaults.NumberOfItemsPerPage;
            DraggableItems = attribute == null || !attribute.DraggableHasValue || attribute.DraggableItems;
            DefaultExpanded = attribute != null && attribute.DefaultExpandedStateHasValue ? attribute.DefaultExpandedState : ListDefaults.OpenListsByDefault;
            ShowIndexLabels = attribute != null && attribute.ShowIndexLabelsHasValue ? attribute.ShowIndexLabels : ListDefaults.ShowIndexLabels;
            ShowFoldout = attribute == null || attribute.ShowFoldout;
            if (attribute == null)
            {
                return;
            }

            HideAddButton = attribute.HideAddButton;
            HideRemoveButton = attribute.HideRemoveButton;
            ListElementLabelName = attribute.ListElementLabelName;
            CustomAddFunction = attribute.CustomAddFunction;
            CustomRemoveElementFunction = attribute.CustomRemoveElementFunction;
            OnTitleBarGUI = attribute.OnTitleBarGUI;
            OnBeginListElementGUI = attribute.OnBeginListElementGUI;
            OnEndListElementGUI = attribute.OnEndListElementGUI;
            ElementColor = attribute.ElementColor;
            AddCopiesLastElement = attribute.AddCopiesLastElement;
        }

        public bool IsTable { get; }

        public bool ShowPaging { get; }

        public int PageSize { get; }

        /// <summary>The attribute's DraggableItems; whether rows can be dragged also needs an editable list (<see cref="Draggable"/>).</summary>
        public bool DraggableItems { get; }

        public bool HideAddButton { get; }

        public bool HideRemoveButton { get; }

        /// <summary>False: the list has no foldout and is always open.</summary>
        public bool ShowFoldout { get; }

        /// <summary>Whether the list starts open before the user toggles it (DefaultExpandedState).</summary>
        public bool DefaultExpanded { get; }

        public bool ShowIndexLabels { get; }

        public bool HidePagingWhileCollapsed => ListDefaults.HidePagingWhileCollapsed;

        public bool HidePagingWhileOnlyOnePage => ListDefaults.HidePagingWhileOnlyOnePage;

        public bool ShowItemCount => ListDefaults.ShowItemCount;

        public string ListElementLabelName { get; }

        public string CustomAddFunction { get; }

        public string CustomRemoveElementFunction { get; }

        public string OnTitleBarGUI { get; }

        public string OnBeginListElementGUI { get; }

        public string OnEndListElementGUI { get; }

        public string ElementColor { get; }

        public bool AddCopiesLastElement { get; }

        /// <summary>The settings of a list member; a member without either attribute gets the defaults.</summary>
        public static ListSettings For(MemberEntry member)
        {
            if (member == null)
            {
                return plain;
            }

            if (!cache.TryGetValue(member, out ListSettings settings))
            {
                bool isTable = member.HasAttribute<TableListAttribute>();
                settings = isTable || member.HasAttribute<ListDrawerSettingsAttribute>() ? new ListSettings(member.GetAttribute<ListDrawerSettingsAttribute>(), isTable) : plain;
                cache.Add(member, settings);
            }

            return settings;
        }

        /// <summary>The list starts open: DefaultExpandedState, or no foldout at all.</summary>
        public bool DefaultOpen => DefaultExpanded || !ShowFoldout;

        public bool Draggable(bool editable)
        {
            return editable && DraggableItems && !IsTable;
        }

        public bool AddVisible(bool editable)
        {
            return editable && !HideAddButton;
        }

        public bool RemoveVisible(bool editable)
        {
            return editable && (IsTable || !HideRemoveButton);
        }

        /// <summary>The golden-master list fields; <paramref name="editable"/> is the node's own enabled state and its editability.</summary>
        public void Describe(bool editable, GoldenMasterProperty record)
        {
            record.listPaging = ShowPaging;
            record.listPageSize = PageSize;
            record.listDraggable = Draggable(editable);
            record.listAddVisible = AddVisible(editable);
            record.listRemoveVisible = RemoveVisible(editable);
            record.listFoldout = ShowFoldout;
            record.listElementLabel = IsTable ? null : ListElementLabelName;
        }
    }
}