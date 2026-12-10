using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// Enum fields (Q20). A plain enum is Unity's enum popup, which honours InspectorName. A [Flags] enum is a popup button whose closed
    /// text is the exact named value's name, else the names of the set single-bit members joined by ", " (unnamed bits dropped, so an
    /// unnamed bit alone reads empty; mixed reads a dash), and whose menu toggles a value's bits: cleared when all are set, ORed in
    /// otherwise; None sets 0. The menu answers through a command event in the next GUI event, as Unity's own popups do.
    /// </summary>
    internal static class EnumControls
    {
        private const string CommandName = "QuetzFlagsMenuChanged";
        private static readonly int FlagsHint = "QuetzFlagsPopup".GetHashCode();
        private static readonly Dictionary<Type, EnumInfo> infos = new Dictionary<Type, EnumInfo>();
        private static readonly GUIContent closedText = new GUIContent();
        private static readonly StringBuilder builder = new StringBuilder();
        private static int pendingControl;
        private static long pendingValue;
        private static bool pending;

        /// <summary>Draws the enum in <paramref name="row"/>; true when a different value was written.</summary>
        public static bool Draw(Rect row, Type enumType, SerializedProperty property, GUIContent label)
        {
            if (enumType == null || !enumType.IsEnum)
            {
                return DrawByIndex(row, property, label);
            }

            EnumInfo info = Info(enumType);
            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                bool mixed = property.hasMultipleDifferentValues;

                // Unity serializes enums as 32-bit values; intValue reads and writes them whatever the managed underlying type.
                long stored = property.intValue;
                if (info.IsFlags)
                {
                    long picked = FlagsPopup(row, scope.Label, info, stored, mixed, out bool changed);
                    if (!changed || picked == stored && !mixed)
                    {
                        return false;
                    }

                    property.intValue = unchecked((int)picked);
                    return true;
                }

                using (new MixedValueScope(mixed))
                {
                    EditorGUI.BeginChangeCheck();
                    Enum chosen = EditorGUI.EnumPopup(row, scope.Label, (Enum)Enum.ToObject(enumType, stored));
                    if (!EditorGUI.EndChangeCheck())
                    {
                        return false;
                    }

                    long value = ToLong(chosen);
                    if (value == stored && !mixed)
                    {
                        return false;
                    }

                    property.intValue = unchecked((int)value);
                    return true;
                }
            }
        }

        /// <summary>The closed text of a flags value (Q20); also used for reflected flags.</summary>
        public static string FlagsText(Type enumType, long value)
        {
            EnumInfo info = Info(enumType);
            for (int i = 0; i < info.Values.Length; i++)
            {
                if (info.Values[i] == value)
                {
                    return info.Names[i];
                }
            }

            builder.Length = 0;
            for (int i = 0; i < info.Values.Length; i++)
            {
                long bits = info.Values[i];
                if (bits != 0 && (bits & (bits - 1)) == 0 && (value & bits) == bits)
                {
                    if (builder.Length > 0)
                    {
                        builder.Append(", ");
                    }

                    builder.Append(info.Names[i]);
                }
            }

            return builder.ToString();
        }

        /// <summary>The Q20 click rule on one named value.</summary>
        public static long Toggle(long value, long bits)
        {
            if (bits == 0)
            {
                return 0;
            }

            return (value & bits) == bits ? value & ~bits : value | bits;
        }

        private static long FlagsPopup(Rect row, GUIContent label, EnumInfo info, long value, bool mixed, out bool changed)
        {
            changed = false;
            int id = GUIUtility.GetControlID(FlagsHint, FocusType.Keyboard, row);
            Rect field = EditorGUI.PrefixLabel(row, id, label);
            Event current = Event.current;
            if (current.type == EventType.ExecuteCommand && current.commandName == CommandName && pending && pendingControl == id)
            {
                pending = false;
                changed = true;
                GUI.changed = true;
                current.Use();
                return pendingValue;
            }

            closedText.text = mixed ? "\u2014" : FlagsText(info.Type, value);
            if (EditorGUI.DropdownButton(field, closedText, FocusType.Keyboard))
            {
                ShowMenu(info, value, id, field);
            }

            return value;
        }

        private static void ShowMenu(EnumInfo info, long value, int id, Rect field)
        {
            EditorWindow window = EditorWindow.focusedWindow;
            GenericMenu menu = new GenericMenu();
            for (int i = 0; i < info.Values.Length; i++)
            {
                long bits = info.Values[i];
                bool on = bits == 0 ? value == 0 : (value & bits) == bits;
                long next = Toggle(value, bits);
                menu.AddItem(new GUIContent(info.Names[i]), on, () =>
                {
                    pendingControl = id;
                    pendingValue = next;
                    pending = true;
                    if (window != null)
                    {
                        window.SendEvent(EditorGUIUtility.CommandEvent(CommandName));
                    }
                });
            }

            menu.DropDown(field);
        }

        /// <summary>A native enum child without a managed type: Unity's display names by index.</summary>
        private static bool DrawByIndex(Rect row, SerializedProperty property, GUIContent label)
        {
            using (PropertyScope scope = new PropertyScope(row, label, property))
            using (new MixedValueScope(property.hasMultipleDifferentValues))
            {
                EditorGUI.BeginChangeCheck();
                int index = EditorGUI.Popup(row, scope.Label.text, property.enumValueIndex, property.enumDisplayNames);
                if (!EditorGUI.EndChangeCheck() || index == property.enumValueIndex && !property.hasMultipleDifferentValues)
                {
                    return false;
                }

                property.enumValueIndex = index;
                return true;
            }
        }

        private static long ToLong(Enum value)
        {
            Type underlying = Enum.GetUnderlyingType(value.GetType());
            return underlying == typeof(ulong) ? unchecked((long)Convert.ToUInt64(value)) : Convert.ToInt64(value);
        }

        private static EnumInfo Info(Type enumType)
        {
            if (!infos.TryGetValue(enumType, out EnumInfo info))
            {
                info = new EnumInfo(enumType);
                infos.Add(enumType, info);
            }

            return info;
        }

        /// <summary>The named values of an enum in declaration order with their InspectorName-aware display names.</summary>
        private sealed class EnumInfo
        {
            public readonly Type Type;
            public readonly bool IsFlags;
            public readonly long[] Values;
            public readonly string[] Names;

            public EnumInfo(Type type)
            {
                Type = type;
                IsFlags = type.IsDefined(typeof(FlagsAttribute), false);
                FieldInfo[] fields = type.GetFields(BindingFlags.Public | BindingFlags.Static);
                Array.Sort(fields, (a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
                Values = new long[fields.Length];
                Names = new string[fields.Length];
                for (int i = 0; i < fields.Length; i++)
                {
                    Values[i] = ToLong((Enum)fields[i].GetValue(null));
                    InspectorNameAttribute inspectorName = fields[i].GetCustomAttribute<InspectorNameAttribute>(false);
                    Names[i] = inspectorName != null ? inspectorName.displayName : ObjectNames.NicifyVariableName(fields[i].Name);
                }
            }
        }
    }
}