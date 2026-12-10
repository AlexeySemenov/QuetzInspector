using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Tree;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>
    /// The value entry of a serialized member. Reading returns the live value of each target through the field chain (projects mutate a
    /// returned class instance in place); writing goes through a single-target SerializedObject so Unity records undo, dirties and
    /// records prefab modifications, in an undo group of its own under one stable name (Decisions.md Q28), and counts as a change of the
    /// member for OnValueChanged.
    /// </summary>
    internal sealed class SerializedValueEntry<T> : QuetzValueEntry<T>
    {
        private SerializedObject[] singleTargets;

        public SerializedValueEntry(QuetzProperty property) : base(property)
        {
        }

        public override int ValueCount => Property.Tree.Targets.Length;

        public override Type BaseValueType => Property.ValueType ?? typeof(T);

        public override Type TypeOfValue
        {
            get
            {
                object value = ValueCount > 0 ? GetWeakValue(0) : null;
                return value != null ? value.GetType() : BaseValueType;
            }
        }

        public override bool IsMixed => Property.State.IsMixed;

        public override T GetValue(int index)
        {
            if (PropertyPathWalker.TryGetValue(Property, index, out object value) && value is T typed)
            {
                return typed;
            }

            if (index == 0 && Property.SerializedProperty != null && TryReadBoxed(Property.SerializedProperty, out T boxed))
            {
                return boxed;
            }

            return default;
        }

        public override void SetValue(int index, T value)
        {
            QuetzPropertyTree tree = Property.Tree;
            if (tree.IsDisposed || index < 0 || index >= ValueCount)
            {
                return;
            }

            if (PropertyPathWalker.TryGetValue(Property, index, out object current) && current is T live)
            {
                if (!typeof(T).IsValueType && ReferenceEquals(live, value))
                {
                    // The drawer changed the live object itself; its own SetDirty moves the fingerprint.
                    return;
                }

                if (EqualityComparer<T>.Default.Equals(live, value))
                {
                    return;
                }
            }

            tree.ApplyIfModified();
            SerializedObject single = SingleTarget(index);
            if (single == null)
            {
                return;
            }

            single.Update();
            SerializedProperty property = single.FindProperty(Property.SerializedProperty.propertyPath);
            if (property == null || !Write(property, value))
            {
                return;
            }

            ValueEntryUndo.BeginGroup();
            single.ApplyModifiedProperties();
            Undo.SetCurrentGroupName("Change " + ValueChangeTracker.UndoLabel(Property));
            tree.ResyncAfterExternalWrite();
            ValueChangeTracker.MarkChanged(Property);
        }

        private SerializedObject SingleTarget(int index)
        {
            Object[] targets = Property.Tree.Targets;
            if (singleTargets == null || singleTargets.Length != targets.Length)
            {
                singleTargets = new SerializedObject[targets.Length];
            }

            if (targets[index] == null)
            {
                return null;
            }

            if (singleTargets[index] == null || singleTargets[index].targetObject != targets[index])
            {
                singleTargets[index] = new SerializedObject(targets[index]);
            }

            return singleTargets[index];
        }

        private static bool Write(SerializedProperty property, T value)
        {
            object boxed = value;
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer when boxed is ulong unsigned:
                    // Convert.ToInt64 throws above long.MaxValue; ulongValue holds every ulong.
                    property.ulongValue = unsigned;
                    return true;
                case SerializedPropertyType.Integer when boxed is IConvertible:
                    property.longValue = Convert.ToInt64(boxed, System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                case SerializedPropertyType.Boolean when boxed is bool flag:
                    property.boolValue = flag;
                    return true;
                case SerializedPropertyType.Float when boxed is IConvertible:
                    property.doubleValue = Convert.ToDouble(boxed, System.Globalization.CultureInfo.InvariantCulture);
                    return true;
                case SerializedPropertyType.String:
                    property.stringValue = boxed as string;
                    return true;
                case SerializedPropertyType.ObjectReference:
                    property.objectReferenceValue = boxed as Object;
                    return true;
                case SerializedPropertyType.Enum when boxed is Enum:
                    property.longValue = Convert.ToInt64(boxed, System.Globalization.CultureInfo.InvariantCulture);
                    return true;
            }

            try
            {
                property.boxedValue = boxed;
                return true;
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is NotSupportedException || exception is ArgumentException)
            {
                Debug.LogError($"[Quetz] Cannot write {property.propertyPath}: {exception.Message}");
                return false;
            }
        }

        private static bool TryReadBoxed(SerializedProperty property, out T value)
        {
            value = default;
            try
            {
                if (property.boxedValue is T typed)
                {
                    value = typed;
                    return true;
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is NotSupportedException || exception is ArgumentException)
            {
                // Unity cannot box every property type; such a value reads as default.
                return false;
            }

            return false;
        }
    }

    /// <summary>
    /// The undo group value-entry writes share: a write opens a group of its own unless the current group is one such a write already
    /// opened, so a drawer's repair is one undo step, apart from the user's own edit or selection change in the same event.
    /// </summary>
    internal static class ValueEntryUndo
    {
        private static int openedGroup = -1;

        public static void BeginGroup()
        {
            if (Undo.GetCurrentGroup() == openedGroup)
            {
                return;
            }

            Undo.IncrementCurrentGroup();
            openedGroup = Undo.GetCurrentGroup();
        }
    }
}