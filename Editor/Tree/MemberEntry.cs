using System;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Utilities;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>Static facts about one member of one type, cached per domain.</summary>
    internal sealed class MemberEntry
    {
        /// <summary>FieldInfo (the backing field for an auto-property), PropertyInfo or MethodInfo; null for a native serialized child.</summary>
        public MemberInfo Member;

        /// <summary>The path segment: field name (backing-field names kept), property or method name.</summary>
        public string Name;

        public MemberCategory Category;

        /// <summary>0 for the topmost declaring type below MonoBehaviour/ScriptableObject/Component/object/ValueType.</summary>
        public int InheritanceDepth;

        /// <summary>The metadata token; for a native child (no FieldInfo) the iterator index.</summary>
        public int DeclarationOrder;

        /// <summary>[PropertyOrder], 0 by default.</summary>
        public float Order;

        /// <summary>The member's attributes in declaration order, then the value type's class-level attributes.</summary>
        public Attribute[] Attributes;

        /// <summary>The declared type; null for methods.</summary>
        public Type ValueType;

        public bool IsUnitySerialized;

        public bool IsStatic;

        /// <summary>A reflected member without a usable setter.</summary>
        public bool IsGetOnly;

        public string NiceName;

        /// <summary>The entry every element of a list shares (ElementEntries): its Member and Name are the list's.</summary>
        public bool IsElement;

        /// <summary>The list's own entry, for an element entry; null otherwise.</summary>
        public MemberEntry CollectionEntry;

        private string getterKey;
        private string getterFault;
        private string hashKey;
        private string formatKey;
        private ExpressionReader<object> valueReader;

        /// <summary>
        /// The member's value on its owner, boxed, compiled once (CompiledAccessors); a field or a readable property only. A property getter is
        /// project code: call it inside InvokeGuard.
        /// </summary>
        public ExpressionReader<object> ValueReader => valueReader ?? (valueReader = CompiledAccessors.MemberValue(Member));

        /// <summary>The log key of a reflected property's getter, built once: Layout reads the getter on every pass.</summary>
        public string GetterKey => getterKey ?? (getterKey = "get:" + TypeNames.Format(Member?.DeclaringType) + "." + Member?.Name);

        /// <summary>The error box text when the getter threw.</summary>
        public string GetterFault => getterFault ?? (getterFault = Member?.Name + ": the getter threw; see the console.");

        /// <summary>The log key of a reflected value's GetHashCode, built once: the undo check hashes the value on every Layout.</summary>
        public string HashKey => hashKey ?? (hashKey = "hash:" + TypeNames.Format(Member?.DeclaringType) + "." + Member?.Name);

        /// <summary>The log key of a reflected value's text (ToString of a formattable value, Count of a collection), built once.</summary>
        public string FormatKey => formatKey ?? (formatKey = "format:" + TypeNames.Format(Member?.DeclaringType) + "." + Member?.Name);

        public T GetAttribute<T>() where T : Attribute
        {
            foreach (Attribute attribute in Attributes)
            {
                if (attribute is T typed)
                {
                    return typed;
                }
            }

            return null;
        }

        public bool HasAttribute<T>() where T : Attribute
        {
            return GetAttribute<T>() != null;
        }
    }
}