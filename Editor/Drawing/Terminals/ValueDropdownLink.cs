using System;
using System.Collections;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Popups;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// ValueDropdown (Decisions.md Q17), one per node: an 18 px field row with the label and, over the value column, one popup button whose
    /// closed text is the matching item's text ("Null" for a null value, with the script icon on a Type member; a dash on mixed targets; the
    /// value's own text when the list does not hold it). A click on the value column opens <see cref="SelectorPopup"/> over the items, with a
    /// search field from ten items and the last target's value highlighted; the pick comes back through <see cref="PopupAnswer"/> and is
    /// written to every target as the event's pending write. The getter (a member name or "@expression") runs when the popup opens and, on
    /// Layout, only when the node's value or the targets' dirty counts moved: never every frame, and drawing writes nothing. A getter that
    /// faults is a tier-0 message, and the member is drawn by its structural terminal meanwhile.
    /// </summary>
    internal sealed class ValueDropdownLink : DrawerLink
    {
        private const int SearchFrom = 10;
        private const string NullText = "Null";

        private static readonly GuardedText formatter = new GuardedText();
        private static readonly GuardedEquals guardedEquals = new GuardedEquals();
        private static readonly SkinIcon scriptIcon = new SkinIcon("cs Script Icon");

        private readonly DrawerLink structural;
        private readonly string getterText;
        private readonly string formatKey;
        private readonly string enumerateKey;
        private readonly string typeKey;
        private readonly Action enumerate;
        private readonly List<object> values = new List<object>();
        private readonly List<string> texts = new List<string>();
        private readonly List<Texture> icons = new List<Texture>();
        private readonly GUIContent closed = new GUIContent();
        private IEnumerable sequence;
        private Type declared;
        private bool seen;
        private long fingerprintSeen;
        private bool mixedSeen;
        private uint hashSeen;
        private object valueSeen;
        private string closedText = string.Empty;
        private Texture closedIcon;
        private bool closedScript;

        private ValueDropdownLink(QuetzProperty node, DrawerLink structural)
        {
            this.structural = structural;
            getterText = node.Member.GetAttribute<ValueDropdownAttribute>().ValuesGetter;
            string key = "value-dropdown:" + TypeNames.Format(node.Tree.RootType) + "." + node.Path;
            formatKey = key + ":ToString";
            enumerateKey = key + ":items";
            typeKey = enumerateKey + ":type";
            enumerate = Enumerate;
        }

        /// <summary>The terminal of a node ValueDropdown draws; <paramref name="structural"/> draws it while its getter faults.</summary>
        public static ValueDropdownLink Create(QuetzProperty node, DrawerLink structural)
        {
            return node.DropdownGetter == null ? null : new ValueDropdownLink(node, structural);
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            if (Event.current.type == EventType.Layout)
            {
                RefreshIfMoved(node);
            }

            if (node.DropdownFault != null)
            {
                return structural.Draw(node, label);
            }

            Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            Rect field = ValueColumn(node, row, label);
            if (PopupAnswer.TryTake(node, out object answer))
            {
                Write(node, answer);
            }

            bool mixed = node.State.IsMixed;
            bool clicked;
            using (IndentScope.Set(0))
            {
                closed.text = mixed ? "\u2014" : closedText;
                // The script icon is taken per draw, so a theme change shows the new skin's icon without the getter running again.
                closed.image = mixed ? null : closedScript ? ScriptIcon() : closedIcon;
                clicked = EditorGUI.DropdownButton(field, closed, FocusType.Keyboard);
            }

            if (clicked)
            {
                // Opening the popup ends the GUI event.
                Open(node, field);
            }

            return true;
        }

        /// <summary>The label (in Unity's property scope on a serialized member) and the value column it leaves; the whole row without a label.</summary>
        internal static Rect ValueColumn(QuetzProperty node, Rect row, GUIContent label)
        {
            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            SerializedProperty property = node.Kind == PropertyKind.Reflected ? null : node.SerializedProperty;
            if (property == null)
            {
                return labelled ? EditorGUI.PrefixLabel(row, label) : EditorGUI.IndentedRect(row);
            }

            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                return labelled ? EditorGUI.PrefixLabel(row, scope.Label) : EditorGUI.IndentedRect(row);
            }
        }

        private void RefreshIfMoved(QuetzProperty node)
        {
            long fingerprint = node.Tree.LastFingerprint;
            bool mixed = node.State.IsMixed;
            SerializedProperty property = node.Kind == PropertyKind.Reflected ? null : node.SerializedProperty;
            uint hash = property != null ? property.contentHash : 0u;
            object value = property == null ? FirstReflected(node) : null;
            if (seen && fingerprint == fingerprintSeen && mixed == mixedSeen && hash == hashSeen && (property != null || SameValue(value, valueSeen)))
            {
                return;
            }

            seen = true;
            fingerprintSeen = fingerprint;
            mixedSeen = mixed;
            hashSeen = hash;
            valueSeen = value;
            ReadItems(node);
            UpdateClosedText(node);
        }

        /// <summary>Runs the getter on the first target's parent and enumerates its items; a fault leaves no items and sets the node's fault.</summary>
        private void ReadItems(QuetzProperty node)
        {
            values.Clear();
            texts.Clear();
            icons.Clear();
            declared = node.ValueType;
            PropertyPathWalker.TryGetParent(node, 0, out object parent);
            string fault;
            if (!node.DropdownGetter.TryEvaluate(parent, out object result, out fault))
            {
                SetFault(node, fault);
                return;
            }

            if (result != null && !(result is IEnumerable))
            {
                fault = "ValueDropdown \"" + getterText + "\": the getter returns " + TypeNames.Format(result.GetType()) + ", not a collection";
                // Its own key: an enumeration that throws later logs its error under enumerateKey (Decisions.md K3).
                InvokeGuard.LogOnce(typeKey, fault + " (" + enumerateKey + ")");
                SetFault(node, fault);
                return;
            }

            sequence = result as IEnumerable;
            bool read = sequence == null || InvokeGuard.TryRun(enumerate, enumerateKey);
            sequence = null;
            if (!read)
            {
                values.Clear();
                texts.Clear();
                icons.Clear();
                SetFault(node, "ValueDropdown \"" + getterText + "\": enumerating the items threw an exception (see the console)");
                return;
            }

            SetFault(node, null);
        }

        private void Enumerate()
        {
            IEnumerable items = sequence;
            foreach (object item in items)
            {
                object value = item;
                string text = null;
                if (item is IValueDropdownItem entry)
                {
                    value = entry.GetValue();
                    text = entry.GetText();
                }

                Texture icon;
                string valueText = ValueText(value, out icon);
                values.Add(value);
                texts.Add(text ?? valueText);
                icons.Add(icon);
            }
        }

        private void SetFault(QuetzProperty node, string fault)
        {
            if (!string.Equals(node.DropdownFault, fault, StringComparison.Ordinal))
            {
                // The tier-0 box follows on the next Layout.
                node.DropdownFault = fault;
                node.Tree.RequestRepaint();
            }
        }

        private void UpdateClosedText(QuetzProperty node)
        {
            closedScript = false;
            if (node.DropdownFault != null || !CurrentValue(node, 0, out object current))
            {
                closedText = string.Empty;
                closedIcon = null;
                return;
            }

            int index = IndexOf(current);
            if (index >= 0)
            {
                closedText = texts[index] ?? string.Empty;
                closedIcon = icons[index];
            }
            else
            {
                closedText = ValueText(current, out closedIcon);
            }

            closedScript = closedIcon != null && ReferenceEquals(closedIcon, ScriptIcon());
        }

        private void Open(QuetzProperty node, Rect field)
        {
            ReadItems(node);
            UpdateClosedText(node);
            if (node.DropdownFault != null)
            {
                return;
            }

            int highlighted = CurrentValue(node, node.Tree.Targets.Length - 1, out object last) ? IndexOf(last) : -1;
            SelectorRow[] rows = new SelectorRow[values.Count];
            for (int i = 0; i < rows.Length; i++)
            {
                rows[i] = new SelectorRow(texts[i], texts[i], icons[i], 0, i);
            }

            object[] picks = values.ToArray();
            EditorWindow window = EditorWindow.focusedWindow ?? EditorWindow.mouseOverWindow;
            QuetzPropertyTree tree = node.Tree;
            string path = node.Path;
            SelectorPopup.Show(field, field.width, rows, highlighted, rows.Length >= SearchFrom, item => PopupAnswer.Send(window, tree, path, picks[item]));
        }

        /// <summary>A pick: written to every target when it differs from the value or the targets differ; nothing that does not fit the member.</summary>
        private void Write(QuetzProperty node, object value)
        {
            if (!node.State.Editable)
            {
                return;
            }

            if (node.Kind == PropertyKind.Reflected)
            {
                if (!Fits(node.ValueType, value))
                {
                    Reject(node, value);
                    return;
                }

                if (node.State.IsMixed || !SameValue(FirstReflected(node), value))
                {
                    ReflectedWriter.Enqueue(node, -1, value);
                }

                return;
            }

            switch (SerializedPick.Write(node.SerializedProperty, node.ValueType, value))
            {
                case SerializedPick.Result.Written:
                    ValueChangeTracker.MarkChanged(node);
                    break;
                case SerializedPick.Result.Rejected:
                    Reject(node, value);
                    break;
            }
        }

        private void Reject(QuetzProperty node, object value)
        {
            string type = value == null ? "null" : TypeNames.Format(value.GetType());
            InvokeGuard.LogOnce(enumerateKey + ":reject:" + type,
                "ValueDropdown on " + TypeNames.Format(node.Tree.RootType) + "." + node.Path + ": a picked " + type + " does not fit the member's " +
                TypeNames.Format(node.ValueType) + "; nothing was written.");
        }

        private int IndexOf(object value)
        {
            for (int i = 0; i < values.Count; i++)
            {
                if (SameValue(values[i], value))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The value of target <paramref name="targetIndex"/>: the live member, read without project code for a serialized member.</summary>
        private static bool CurrentValue(QuetzProperty node, int targetIndex, out object value)
        {
            if (node.Kind == PropertyKind.Reflected)
            {
                object[] read = node.State.ReflectedValues;
                value = read != null && targetIndex >= 0 && targetIndex < read.Length ? read[targetIndex] : null;
                return true;
            }

            return PropertyPathWalker.TryGetValue(node, Math.Max(0, targetIndex), out value);
        }

        private static object FirstReflected(QuetzProperty node)
        {
            object[] read = node.State.ReflectedValues;
            return read != null && read.Length > 0 ? read[0] : null;
        }

        /// <summary>An item's text without one of its own: a Type by its declaring type and name, null as "Null", anything else its ToString.</summary>
        private string ValueText(object value, out Texture icon)
        {
            icon = null;
            if (value is Type type)
            {
                icon = ScriptIcon();
                return type.DeclaringType != null ? type.DeclaringType.Name + "." + type.Name : type.Name;
            }

            if (value == null || value is Object unityObject && unityObject == null)
            {
                icon = declared == typeof(Type) ? ScriptIcon() : null;
                return NullText;
            }

            if (value is Sprite sprite)
            {
                icon = AssetPreview.GetMiniThumbnail(sprite);
            }

            return formatter.TryFormat(value, formatKey, out string text) ? text : TypeNames.Format(value.GetType());
        }

        /// <summary>The current skin's script icon (the dark skin's d_ variant), which follows an editor-theme switch.</summary>
        private static Texture ScriptIcon()
        {
            return scriptIcon.Image;
        }

        private static bool Fits(Type type, object value)
        {
            if (type == null)
            {
                return false;
            }

            return value == null ? !type.IsValueType || Nullable.GetUnderlyingType(type) != null : type.IsInstanceOfType(value);
        }

        /// <summary>Unity objects by Unity's equality, other values by Equals; the Equals of a project type runs inside InvokeGuard.</summary>
        internal static bool SameValue(object a, object b)
        {
            if (ReferenceEquals(a, b))
            {
                return true;
            }

            if (a is Object || b is Object)
            {
                if (a != null && !(a is Object) || b != null && !(b is Object))
                {
                    return false;
                }

                return (Object)a == (Object)b;
            }

            if (a == null || b == null)
            {
                return false;
            }

            Type type = a.GetType();
            if (type.IsPrimitive || type.IsEnum || a is string || a is Type || a is decimal)
            {
                return a.Equals(b);
            }

            return guardedEquals.Same(a, b);
        }

        /// <summary>A project value's Equals inside InvokeGuard through a delegate made once; a throw counts as different (logged once).</summary>
        private sealed class GuardedEquals
        {
            private readonly Func<bool> call;
            private object left;
            private object right;

            public GuardedEquals()
            {
                call = Call;
            }

            public bool Same(object a, object b)
            {
                left = a;
                right = b;
                bool ran = InvokeGuard.TryGet(call, "value-dropdown-equals", out bool same);
                left = null;
                right = null;
                return ran && same;
            }

            private bool Call()
            {
                object a = left;
                object b = right;
                return a.Equals(b);
            }
        }
    }

    /// <summary>
    /// A picked value written into a serialized member as the event's pending write: a whole number or an enum into a whole-number or enum
    /// member only when it fits the member's type (an enum member's underlying type), a whole or real number into a float or double member
    /// only within its range, the exact type otherwise. Anything else is refused and never written wrapped or clamped.
    /// </summary>
    internal static class SerializedPick
    {
        public enum Result
        {
            Unchanged,
            Written,
            Rejected
        }

        public static Result Write(SerializedProperty property, Type valueType, object value)
        {
            bool mixed = property.hasMultipleDifferentValues;
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.Enum:
                    if (!TryWhole(value, out long whole, out bool aboveLong) || !FitsWhole(valueType, whole, aboveLong))
                    {
                        return Result.Rejected;
                    }

                    if (Type.GetTypeCode(valueType) == TypeCode.UInt64)
                    {
                        // longValue reads a ulong above long.MaxValue as negative; ulongValue holds every ulong.
                        ulong unsigned = unchecked((ulong)whole);
                        if (!mixed && property.ulongValue == unsigned)
                        {
                            return Result.Unchanged;
                        }

                        property.ulongValue = unsigned;
                        return Result.Written;
                    }

                    // The value fits the member, and longValue reads and writes every whole number and enum width Unity serializes exactly
                    // (intValue would clamp a uint above int.MaxValue to 0).
                    if (!mixed && property.longValue == whole)
                    {
                        return Result.Unchanged;
                    }

                    property.longValue = whole;
                    return Result.Written;
                case SerializedPropertyType.Boolean:
                    if (!(value is bool flag))
                    {
                        return Result.Rejected;
                    }

                    if (!mixed && property.boolValue == flag)
                    {
                        return Result.Unchanged;
                    }

                    property.boolValue = flag;
                    return Result.Written;
                case SerializedPropertyType.Float:
                    if (!TryReal(value, out double real))
                    {
                        return Result.Rejected;
                    }

                    if (valueType == typeof(double))
                    {
                        if (!mixed && property.doubleValue.Equals(real))
                        {
                            return Result.Unchanged;
                        }

                        property.doubleValue = real;
                        return Result.Written;
                    }

                    float single = (float)real;
                    if (float.IsInfinity(single) && !double.IsInfinity(real))
                    {
                        // A finite double beyond float's range does not fit a float member.
                        return Result.Rejected;
                    }

                    if (!mixed && property.floatValue.Equals(single))
                    {
                        return Result.Unchanged;
                    }

                    property.floatValue = single;
                    return Result.Written;
                case SerializedPropertyType.String:
                    if (value != null && !(value is string))
                    {
                        return Result.Rejected;
                    }

                    string text = (string)value ?? string.Empty;
                    if (!mixed && string.Equals(property.stringValue, text, StringComparison.Ordinal))
                    {
                        return Result.Unchanged;
                    }

                    property.stringValue = text;
                    return Result.Written;
                case SerializedPropertyType.ObjectReference:
                    Object picked = value as Object;
                    if (value != null && !(value is Object) || !ReferenceEquals(picked, null) && valueType != null && !valueType.IsInstanceOfType(picked))
                    {
                        return Result.Rejected;
                    }

                    if (!mixed && property.objectReferenceValue == picked)
                    {
                        return Result.Unchanged;
                    }

                    property.objectReferenceValue = picked;
                    return Result.Written;
                default:
                    return WriteBoxed(property, valueType, value, mixed);
            }
        }

        private static Result WriteBoxed(SerializedProperty property, Type valueType, object value, bool mixed)
        {
            if (value == null || valueType == null || !valueType.IsInstanceOfType(value))
            {
                return Result.Rejected;
            }

            try
            {
                if (!mixed && Equals(property.boxedValue, value))
                {
                    return Result.Unchanged;
                }

                property.boxedValue = value;
                return Result.Written;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // Unity refuses a boxed value of a shape it does not serialize this way.
                return Result.Rejected;
            }
        }

        /// <summary>
        /// Whether a whole number fits the member's own type, or an enum member's underlying type; <paramref name="aboveLong"/> marks a ulong
        /// above long.MaxValue, held in <paramref name="whole"/> by its bits.
        /// </summary>
        private static bool FitsWhole(Type valueType, long whole, bool aboveLong)
        {
            // Type.GetTypeCode answers an enum type's underlying type, and Empty for null.
            switch (Type.GetTypeCode(valueType))
            {
                case TypeCode.UInt64:
                    return aboveLong || whole >= 0L;
                case TypeCode.Int64:
                    return !aboveLong;
                case TypeCode.Int32:
                    return !aboveLong && whole >= int.MinValue && whole <= int.MaxValue;
                case TypeCode.UInt32:
                    return !aboveLong && whole >= 0L && whole <= uint.MaxValue;
                case TypeCode.Int16:
                    return !aboveLong && whole >= short.MinValue && whole <= short.MaxValue;
                case TypeCode.UInt16:
                    return !aboveLong && whole >= 0L && whole <= ushort.MaxValue;
                case TypeCode.SByte:
                    return !aboveLong && whole >= sbyte.MinValue && whole <= sbyte.MaxValue;
                case TypeCode.Byte:
                    return !aboveLong && whole >= 0L && whole <= byte.MaxValue;
                default:
                    return false;
            }
        }

        private static bool TryWhole(object value, out long whole, out bool aboveLong)
        {
            aboveLong = false;
            switch (value)
            {
                case Enum named:
                    whole = EnumControls.ValueOf(named);
                    aboveLong = whole < 0L && Type.GetTypeCode(named.GetType()) == TypeCode.UInt64;
                    return true;
                case int i:
                    whole = i;
                    return true;
                case long l:
                    whole = l;
                    return true;
                case short s:
                    whole = s;
                    return true;
                case byte b:
                    whole = b;
                    return true;
                case sbyte sb:
                    whole = sb;
                    return true;
                case ushort us:
                    whole = us;
                    return true;
                case uint ui:
                    whole = ui;
                    return true;
                case ulong ul:
                    whole = unchecked((long)ul);
                    aboveLong = ul > long.MaxValue;
                    return true;
                default:
                    whole = 0L;
                    return false;
            }
        }

        private static bool TryReal(object value, out double real)
        {
            switch (value)
            {
                case float f:
                    real = f;
                    return true;
                case double d:
                    real = d;
                    return true;
                case ulong ul:
                    real = ul;
                    return true;
                case Enum _:
                    real = 0d;
                    return false;
                default:
                    bool whole = TryWhole(value, out long number, out bool _);
                    real = number;
                    return whole;
            }
        }
    }
}