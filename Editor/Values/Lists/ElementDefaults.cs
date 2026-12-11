using System;
using System.Reflection;
using System.Runtime.Serialization;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// The element a list's '+' adds (Decisions.md, Q13): 0 for a number, the enum's first member, "" for a string, a struct's default, a class
    /// built by its parameterless constructor of any access (initializers kept), or left uninitialized when it has none, and null for a Unity
    /// object or a managed reference. It is written into a slot Unity has just made as a copy of its neighbour, so nothing of the copy is
    /// kept: a composite is written whole through boxedValue (which gives managed references inside it new ids, Spikes.md SP4); where the
    /// setter refuses, the slot is reset child by child (leaves to defaults, managed references to null, arrays emptied) and the new
    /// instance's leaf values are written over it.
    /// </summary>
    internal static class ElementDefaults
    {
        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        /// <summary>The fresh value of <paramref name="type"/>; null for a Unity object, an abstract type or no type. Project constructors run.</summary>
        public static object Create(Type type, string context)
        {
            if (type == null || typeof(Object).IsAssignableFrom(type) || type.IsAbstract || type.IsInterface || type.ContainsGenericParameters)
            {
                return null;
            }

            if (type == typeof(string))
            {
                return string.Empty;
            }

            if (type.IsEnum)
            {
                Array values = Enum.GetValues(type);
                return values.Length > 0 ? values.GetValue(0) : Activator.CreateInstance(type);
            }

            if (type.IsValueType)
            {
                return Activator.CreateInstance(type);
            }

            if (type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null)
            {
                object created = null;
                if (InvokeGuard.TryRunReported(() => created = Activator.CreateInstance(type, true), context + ": the constructor of " + type.Name))
                {
                    return created;
                }
            }

            // Q13: a class without a parameterless constructor (or whose constructor threw) is added as an instance with its fields zeroed.
            return FormatterServices.GetUninitializedObject(type);
        }

        /// <summary>Writes the fresh value of <paramref name="elementType"/> into <paramref name="element"/> (not applied).</summary>
        public static void Write(SerializedProperty element, Type elementType, string context)
        {
            switch (element.propertyType)
            {
                case SerializedPropertyType.ObjectReference:
                    element.objectReferenceValue = null;
                    return;
                case SerializedPropertyType.ManagedReference:
                    // Q13: a managed-reference slot gets an instance only from the type picker.
                    element.managedReferenceValue = null;
                    return;
                default:
                    WriteValue(element, Create(elementType, context));
                    return;
            }
        }

        /// <summary>Writes <paramref name="value"/> (a value the project made, or a default) into <paramref name="element"/> (not applied).</summary>
        public static void WriteValue(SerializedProperty element, object value)
        {
            switch (element.propertyType)
            {
                case SerializedPropertyType.ObjectReference:
                    element.objectReferenceValue = value as Object;
                    return;
                case SerializedPropertyType.ManagedReference:
                    element.managedReferenceValue = value;
                    return;
            }

            if (TryWriteLeaf(element, value, value != null))
            {
                return;
            }

            if (value != null)
            {
                try
                {
                    element.boxedValue = value;
                    return;
                }
                catch (Exception exception) when (exception is InvalidOperationException || exception is NotSupportedException || exception is ArgumentException)
                {
                    // A Unity version whose setter refuses this shape: the slot is rebuilt child by child below.
                }
            }

            WriteChildren(element, value);
        }

        /// <summary>
        /// Resets every child of <paramref name="element"/> (leaves to defaults, managed references to null, arrays to size 0), then writes the leaf
        /// values of <paramref name="instance"/> over it; nothing is applied.
        /// </summary>
        internal static void ResetChildren(SerializedProperty element, object instance)
        {
            if (!TryWriteLeaf(element, instance, instance != null))
            {
                WriteChildren(element, instance);
            }
        }

        private static void WriteChildren(SerializedProperty parent, object instance)
        {
            SerializedProperty child = parent.Copy();
            SerializedProperty end = parent.GetEndProperty();
            if (!child.Next(true))
            {
                return;
            }

            int depth = parent.depth + 1;
            do
            {
                if (SerializedProperty.EqualContents(child, end))
                {
                    return;
                }

                if (child.depth != depth)
                {
                    continue;
                }

                object value = instance != null ? ReadField(instance, child.name) : null;
                if (child.propertyType == SerializedPropertyType.ManagedReference)
                {
                    child.managedReferenceValue = null;
                }
                else if (child.isArray && child.propertyType != SerializedPropertyType.String)
                {
                    child.arraySize = 0;
                }
                else if (!TryWriteLeaf(child, value, value != null))
                {
                    WriteChildren(child, value);
                }
            }
            while (child.Next(false));
        }

        /// <summary>
        /// Writes a leaf: <paramref name="value"/> when <paramref name="hasValue"/>, else the type's default. False for a composite, whose children
        /// are written one by one.
        /// </summary>
        private static bool TryWriteLeaf(SerializedProperty property, object value, bool hasValue)
        {
            System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    if (value is ulong unsigned)
                    {
                        property.ulongValue = unsigned;
                    }
                    else
                    {
                        property.longValue = hasValue && value is IConvertible ? Convert.ToInt64(value, invariant) : 0L;
                    }

                    return true;
                case SerializedPropertyType.Boolean:
                    property.boolValue = hasValue && value is bool flag && flag;
                    return true;
                case SerializedPropertyType.Float:
                    property.doubleValue = hasValue && value is IConvertible ? Convert.ToDouble(value, invariant) : 0d;
                    return true;
                case SerializedPropertyType.String:
                    property.stringValue = hasValue ? value as string ?? string.Empty : string.Empty;
                    return true;
                case SerializedPropertyType.Character:
                    property.intValue = hasValue && value is char character ? character : 0;
                    return true;
                case SerializedPropertyType.Enum:
                    property.longValue = hasValue && value is IConvertible ? Convert.ToInt64(value, invariant) : 0L;
                    return true;
                case SerializedPropertyType.LayerMask:
                    property.intValue = hasValue && value is LayerMask mask ? mask.value : 0;
                    return true;
                case SerializedPropertyType.ObjectReference:
                    property.objectReferenceValue = hasValue ? value as Object : null;
                    return true;
                case SerializedPropertyType.ManagedReference:
                    property.managedReferenceValue = null;
                    return true;
                case SerializedPropertyType.Color:
                    property.colorValue = hasValue && value is Color color ? color : default;
                    return true;
                case SerializedPropertyType.Vector2:
                    property.vector2Value = hasValue && value is Vector2 vector2 ? vector2 : default;
                    return true;
                case SerializedPropertyType.Vector3:
                    property.vector3Value = hasValue && value is Vector3 vector3 ? vector3 : default;
                    return true;
                case SerializedPropertyType.Vector4:
                    property.vector4Value = hasValue && value is Vector4 vector4 ? vector4 : default;
                    return true;
                case SerializedPropertyType.Vector2Int:
                    property.vector2IntValue = hasValue && value is Vector2Int vector2Int ? vector2Int : default;
                    return true;
                case SerializedPropertyType.Vector3Int:
                    property.vector3IntValue = hasValue && value is Vector3Int vector3Int ? vector3Int : default;
                    return true;
                case SerializedPropertyType.Quaternion:
                    property.quaternionValue = hasValue && value is Quaternion quaternion ? quaternion : default;
                    return true;
                case SerializedPropertyType.Rect:
                    property.rectValue = hasValue && value is Rect rect ? rect : default;
                    return true;
                case SerializedPropertyType.RectInt:
                    property.rectIntValue = hasValue && value is RectInt rectInt ? rectInt : default;
                    return true;
                case SerializedPropertyType.Bounds:
                    property.boundsValue = hasValue && value is Bounds bounds ? bounds : default;
                    return true;
                case SerializedPropertyType.BoundsInt:
                    property.boundsIntValue = hasValue && value is BoundsInt boundsInt ? boundsInt : default;
                    return true;
                case SerializedPropertyType.AnimationCurve:
                    property.animationCurveValue = hasValue ? value as AnimationCurve ?? new AnimationCurve() : new AnimationCurve();
                    return true;
                case SerializedPropertyType.Gradient:
                    property.gradientValue = hasValue ? value as Gradient ?? new Gradient() : new Gradient();
                    return true;
                case SerializedPropertyType.Hash128:
                    property.hash128Value = hasValue && value is Hash128 hash ? hash : default;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The value of the serialized field <paramref name="name"/> on <paramref name="instance"/> or its base types; null when there is none.</summary>
        private static object ReadField(object instance, string name)
        {
            for (Type type = instance.GetType(); type != null && type != typeof(object); type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, InstanceFields);
                if (field != null)
                {
                    return field.GetValue(instance);
                }
            }

            return null;
        }
    }
}