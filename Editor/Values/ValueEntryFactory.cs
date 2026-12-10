using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Tree;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>Creates a node's value entry typed by its declared type, through constructors cached per type.</summary>
    internal static class ValueEntryFactory
    {
        private static readonly Dictionary<Type, ConstructorInfo> serializedConstructors = new Dictionary<Type, ConstructorInfo>();
        private static readonly Dictionary<Type, ConstructorInfo> reflectedConstructors = new Dictionary<Type, ConstructorInfo>();
        private static readonly Type[] constructorParameters = { typeof(QuetzProperty) };

        /// <summary>A SerializedValueEntry for a serialized node, a ReflectedValueEntry for a [ShowInInspector] member; null for groups and methods.</summary>
        public static QuetzValueEntry Create(QuetzProperty node)
        {
            if (node.Kind == PropertyKind.Group || node.Kind == PropertyKind.Method || node.Kind == PropertyKind.RectPart)
            {
                return null;
            }

            Type valueType = node.ValueType;
            if (valueType == null || valueType.ContainsGenericParameters || valueType.IsByRef || valueType.IsPointer || valueType == typeof(void))
            {
                return null;
            }

            if (node.Kind == PropertyKind.Reflected)
            {
                return Construct(reflectedConstructors, typeof(ReflectedValueEntry<>), valueType, node);
            }

            return node.SerializedProperty == null ? null : Construct(serializedConstructors, typeof(SerializedValueEntry<>), valueType, node);
        }

        private static QuetzValueEntry Construct(Dictionary<Type, ConstructorInfo> cache, Type definition, Type valueType, QuetzProperty node)
        {
            if (!cache.TryGetValue(valueType, out ConstructorInfo constructor))
            {
                try
                {
                    constructor = definition.MakeGenericType(valueType).GetConstructor(constructorParameters);
                }
                catch (ArgumentException)
                {
                    // A type that cannot be a generic argument (a by-ref-like type) has no value entry.
                    constructor = null;
                }

                cache.Add(valueType, constructor);
            }

            return constructor?.Invoke(new object[] { node }) as QuetzValueEntry;
        }
    }
}