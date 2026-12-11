using System;
using System.Collections.Generic;
using UnityEditor.IMGUI.Controls;
using UnityEditorInternal;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Popups
{
    /// <summary>A searchable dropdown in which a '/' in an item name builds a sub-menu.</summary>
    internal sealed class QuetzDropdown : AdvancedDropdown
    {
        private const float MinimumWidth = 240f;
        private const float MinimumHeight = 300f;

        private readonly string title;
        private readonly IReadOnlyList<string> names;
        private readonly Action<int> onSelected;
        private readonly List<AdvancedDropdownItem> leaves = new List<AdvancedDropdownItem>();

        private QuetzDropdown(string title, IReadOnlyList<string> names, Action<int> onSelected) : base(new AdvancedDropdownState())
        {
            this.title = title;
            this.names = names;
            this.onSelected = onSelected;
            minimumSize = new Vector2(MinimumWidth, MinimumHeight);
        }

        public static void Show<T>(Rect activatorRect, string title, IReadOnlyList<T> items, Func<T, string> getItemName, Action<T> onSelected)
        {
            string[] names = new string[items.Count];
            for (int i = 0; i < items.Count; i++)
            {
                names[i] = getItemName != null ? getItemName(items[i]) : items[i]?.ToString();
            }

            QuetzDropdown dropdown = new QuetzDropdown(title, names, index => onSelected(items[index]));
            dropdown.Show(activatorRect);
        }

        protected override AdvancedDropdownItem BuildRoot()
        {
            AdvancedDropdownItem root = new AdvancedDropdownItem(title);
            Dictionary<string, AdvancedDropdownItem> folders = new Dictionary<string, AdvancedDropdownItem>();
            leaves.Clear();
            for (int i = 0; i < names.Count; i++)
            {
                string name = names[i] ?? string.Empty;
                string[] segments = name.Split('/');
                AdvancedDropdownItem parent = root;
                string folderPath = string.Empty;
                for (int s = 0; s < segments.Length - 1; s++)
                {
                    folderPath = folderPath.Length == 0 ? segments[s] : folderPath + "/" + segments[s];
                    if (!folders.TryGetValue(folderPath, out AdvancedDropdownItem folder))
                    {
                        folder = new AdvancedDropdownItem(segments[s]);
                        parent.AddChild(folder);
                        folders.Add(folderPath, folder);
                    }

                    parent = folder;
                }

                AdvancedDropdownItem leaf = new AdvancedDropdownItem(segments[segments.Length - 1]);
                parent.AddChild(leaf);
                leaves.Add(leaf);
            }

            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            int index = IndexOf(item);
            if (index < 0)
            {
                return;
            }

            try
            {
                onSelected(index);
            }
            catch (Exception exception)
            {
                // Project callbacks run outside the inspector's GUI pass; a failure must not break the popup.
                Debug.LogException(exception);
            }

            InternalEditorUtility.RepaintAllViews();
        }

        // The item's position among the leaves BuildRoot made. Unity 6000.3 keeps its own ids on the items (a value set through id does not
        // hold), so the item is found by reference, then by a leaf name no other leaf has; a folder or an unknown item is -1.
        private int IndexOf(AdvancedDropdownItem item)
        {
            int byName = -1;
            for (int i = 0; i < leaves.Count; i++)
            {
                if (ReferenceEquals(leaves[i], item))
                {
                    return i;
                }

                if (item != null && leaves[i].name == item.name)
                {
                    byName = byName == -1 ? i : -2;
                }
            }

            return byName >= 0 ? byName : -1;
        }
    }
}