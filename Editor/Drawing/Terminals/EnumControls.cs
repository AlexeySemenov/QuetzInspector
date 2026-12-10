using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using PD.QuetzInspector.Editor.Popups;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// Enum fields (Q20). A plain enum is Unity's enum popup, which honours InspectorName. A [Flags] enum is a popup button whose closed
    /// text is the exact named value's name, else the names of the set single-bit members joined by ", " (unnamed bits dropped, so an
    /// unnamed bit alone reads empty; mixed reads a dash), and whose menu toggles a value's bits: cleared when all are set, ORed in
    /// otherwise; None sets 0. With targets holding different values an item is checked when every target holds its bits, and picking it
    /// clears them on each target when checked and sets them on each otherwise, so each keeps its other and unnamed bits. The menu answers
    /// through PopupAnswer, a command event to the inspector, as Unity's own popups do.
    /// </summary>
    internal static class EnumControls
    {
        private static readonly int FlagsHint = "QuetzFlagsPopup".GetHashCode();
        private static readonly Dictionary<Type, EnumInfo> infos = new Dictionary<Type, EnumInfo>();
        private static readonly GUIContent closedText = new GUIContent();
        private static readonly StringBuilder builder = new StringBuilder();

        /// <summary>Draws the enum in <paramref name="row"/>; true when a different value was written.</summary>
        public static bool Draw(Rect row, QuetzProperty node, Type enumType, SerializedProperty property, GUIContent label)
        {
            if (enumType == null || !enumType.IsEnum)
            {
                return DrawByIndex(row, property, label);
            }

            EnumInfo info = Info(enumType);
            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                bool mixed = property.hasMultipleDifferentValues;

                // longValue reads and writes every enum width Unity serializes exactly; intValue reads a uint enum above int.MaxValue as negative
                // and clamps that write to 0.
                long stored = property.longValue;
                if (info.IsFlags)
                {
                    object answer = FlagsPopup(row, node, scope.Label, info, stored, mixed);
                    if (answer is FlagsToggle toggle)
                    {
                        return WriteFlagsPerTarget(node.Tree, property.propertyPath, toggle.Bits, toggle.Clear);
                    }

                    if (!(answer is long picked) || picked == stored && !mixed)
                    {
                        return false;
                    }

                    property.longValue = picked;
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

                    property.longValue = value;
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

        /// <summary>The named values of an enum in declaration order and their display names (InspectorName honoured), cached per type.</summary>
        public static void NamedValues(Type enumType, out long[] values, out string[] names, out bool isFlags)
        {
            EnumInfo info = Info(enumType);
            values = info.Values;
            names = info.Names;
            isFlags = info.IsFlags;
        }

        /// <summary>A boxed enum value as a long (ulong enums bit for bit); 0 for anything else.</summary>
        public static long ValueOf(object value)
        {
            return value is Enum named ? ToLong(named) : 0L;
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

        /// <summary>
        /// A flags value toggled on targets holding different values (Q20): <paramref name="bits"/> are cleared on each target when every
        /// target holds all of them and set on each otherwise. Each target keeps its other and unnamed bits; true when one was written.
        /// </summary>
        public static bool ToggleFlagsPerTarget(QuetzPropertyTree tree, string path, long bits)
        {
            tree.ApplyIfModified();
            return WriteFlagsPerTarget(tree, path, bits, AllHold(TargetValues(tree, path), bits));
        }

        /// <summary>
        /// The flags menu of a serialized flags node: one item per named value, checked when its bits are set (None at 0), on every target
        /// when they hold different values. An item answers the toggled value, or on different values a toggle each target applies to its own.
        /// </summary>
        internal static GenericMenu FlagsMenu(QuetzProperty node)
        {
            SerializedProperty property = node.SerializedProperty;
            EnumInfo info = Info(node.ValueType);
            long value = property.longValue;
            long[] held = property.hasMultipleDifferentValues ? TargetValues(node.Tree, property.propertyPath) : null;
            EditorWindow window = EditorWindow.focusedWindow;
            QuetzPropertyTree tree = node.Tree;
            string path = node.Path;
            GenericMenu menu = new GenericMenu();
            for (int i = 0; i < info.Values.Length; i++)
            {
                long bits = info.Values[i];
                bool on;
                object answer;
                if (held != null && bits != 0)
                {
                    on = AllHold(held, bits);
                    answer = new FlagsToggle(bits, on);
                }
                else
                {
                    on = bits == 0 ? held == null && value == 0 : (value & bits) == bits;
                    answer = Toggle(value, bits);
                }

                menu.AddItem(new GUIContent(info.Names[i]), on, () => PopupAnswer.Send(window, tree, path, answer));
            }

            return menu;
        }

        /// <summary>The flags popup button; the answer its menu sent in this event (a long or a FlagsToggle), or null.</summary>
        private static object FlagsPopup(Rect row, QuetzProperty node, GUIContent label, EnumInfo info, long value, bool mixed)
        {
            int id = GUIUtility.GetControlID(FlagsHint, FocusType.Keyboard, row);
            Rect field = EditorGUI.PrefixLabel(row, id, label);
            if (PopupAnswer.TryTake(node, out object answer))
            {
                return answer;
            }

            closedText.text = mixed ? "\u2014" : FlagsText(info.Type, value);
            if (EditorGUI.DropdownButton(field, closedText, FocusType.Keyboard))
            {
                FlagsMenu(node).DropDown(field);
            }

            return null;
        }

        /// <summary>Each target's value of the enum at <paramref name="path"/>, read through its own SerializedObject (on a click only).</summary>
        private static long[] TargetValues(QuetzPropertyTree tree, string path)
        {
            Object[] targets = tree.Targets;
            long[] values = new long[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                using (SerializedObject single = new SerializedObject(targets[i]))
                {
                    SerializedProperty own = single.FindProperty(path);
                    values[i] = own != null ? own.longValue : 0L;
                }
            }

            return values;
        }

        private static bool AllHold(long[] values, long bits)
        {
            for (int i = 0; i < values.Length; i++)
            {
                if ((values[i] & bits) != bits)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Clears or sets <paramref name="bits"/> in each target's own value, through one SerializedObject per target after the tree's pending
        /// writes, so every target's write lands in the event's undo group; the tree reads the targets again after.
        /// </summary>
        private static bool WriteFlagsPerTarget(QuetzPropertyTree tree, string path, long bits, bool clear)
        {
            tree.ApplyIfModified();
            bool written = false;
            foreach (Object target in tree.Targets)
            {
                using (SerializedObject single = new SerializedObject(target))
                {
                    SerializedProperty own = single.FindProperty(path);
                    if (own == null)
                    {
                        continue;
                    }

                    long value = own.longValue;
                    long next = clear ? value & ~bits : value | bits;
                    if (next == value)
                    {
                        continue;
                    }

                    own.longValue = next;
                    single.ApplyModifiedProperties();
                    written = true;
                }
            }

            tree.ResyncAfterExternalWrite();
            return written;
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

        /// <summary>A flags menu pick on targets holding different values: the bits to clear on every target, or to set on every target.</summary>
        private sealed class FlagsToggle
        {
            public readonly long Bits;
            public readonly bool Clear;

            public FlagsToggle(long bits, bool clear)
            {
                Bits = bits;
                Clear = clear;
            }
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