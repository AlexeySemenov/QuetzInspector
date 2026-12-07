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
            AdvancedDropdownItem root = new AdvancedDropdownItem(title) { id = -1 };
            Dictionary<string, AdvancedDropdownItem> folders = new Dictionary<string, AdvancedDropdownItem>();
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
                        folder = new AdvancedDropdownItem(segments[s]) { id = -1 };
                        parent.AddChild(folder);
                        folders.Add(folderPath, folder);
                    }

                    parent = folder;
                }

                parent.AddChild(new AdvancedDropdownItem(segments[segments.Length - 1]) { id = i });
            }

            return root;
        }

        protected override void ItemSelected(AdvancedDropdownItem item)
        {
            if (item.id < 0 || item.id >= names.Count)
            {
                return;
            }

            try
            {
                onSelected(item.id);
            }
            catch (Exception exception)
            {
                // Project callbacks run outside the inspector's GUI pass; a failure must not break the popup.
                Debug.LogException(exception);
            }

            InternalEditorUtility.RepaintAllViews();
        }
    }
}