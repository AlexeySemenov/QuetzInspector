using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// Reads the item texts of a GenericMenu for the golden master. GenericMenu exposes no item list, so this reads Unity's
    /// private m_MenuItems; when that field changes, the dump records the menu as unavailable instead of failing. A disabled
    /// item, one without a callback, is suffixed with " (disabled)".
    /// </summary>
    internal static class GenericMenuReader
    {
        public const string Unavailable = "<unavailable>";
        private const string Separator = "---";
        private const string DisabledSuffix = " (disabled)";
        private const BindingFlags ItemFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly FieldInfo itemsField = typeof(GenericMenu).GetField("m_MenuItems", BindingFlags.Instance | BindingFlags.NonPublic);

        public static string[] ReadItems(GenericMenu menu)
        {
            if (itemsField == null || !(itemsField.GetValue(menu) is IEnumerable items))
            {
                return new[] { Unavailable };
            }

            List<string> texts = new List<string>();
            foreach (object item in items)
            {
                if (item == null)
                {
                    continue;
                }

                System.Type itemType = item.GetType();
                if (itemType.GetField("separator", ItemFields)?.GetValue(item) is bool isSeparator && isSeparator)
                {
                    texts.Add(Separator);
                    continue;
                }

                string text = itemType.GetField("content", ItemFields)?.GetValue(item) is GUIContent content ? content.text : Unavailable;
                bool hasCallback = itemType.GetField("func", ItemFields)?.GetValue(item) != null || itemType.GetField("func2", ItemFields)?.GetValue(item) != null;
                texts.Add(hasCallback ? text : text + DisabledSuffix);
            }

            return texts.ToArray();
        }
    }
}