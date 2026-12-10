using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// Reaches the live objects behind a node, per target: the chain of FieldInfos from the root object to the node's owner, group nodes
    /// skipped. Reads go through readers compiled once per chain and member (CompiledAccessors), so Layout runs no reflection; a struct step
    /// reads a boxed copy. The write path walks the FieldInfos, and a write into a struct writes it back up the chain. boxedValue is never
    /// used to reach a live object: it returns a copy. The chain and its reader are cached on the node.
    /// </summary>
    internal static class PropertyPathWalker
    {
        private static readonly GuardedGetter guardedGetter = new GuardedGetter();

        /// <summary>The live object that declares the node's member on target <paramref name="targetIndex"/>.</summary>
        public static bool TryGetParent(QuetzProperty node, int targetIndex, out object parent)
        {
            parent = null;
            ExpressionReader<object> reader = GetParentReader(node);
            UnityEngine.Object[] targets = node.Tree.Targets;
            if (reader == null || targetIndex < 0 || targetIndex >= targets.Length || targets[targetIndex] == null)
            {
                return false;
            }

            return reader(targets[targetIndex], out parent);
        }

        /// <summary>The fields from a target to the node's parent (group nodes skipped); null when one step is not a field.</summary>
        public static FieldInfo[] ParentFields(QuetzProperty node)
        {
            return GetChain(node);
        }

        public static bool TryGetValue(QuetzProperty node, int targetIndex, out object value)
        {
            return TryGetValue(node, targetIndex, out value, out _);
        }

        /// <summary>The live value of the node's member; <paramref name="fault"/> is set when project code threw.</summary>
        public static bool TryGetValue(QuetzProperty node, int targetIndex, out object value, out string fault)
        {
            value = null;
            fault = null;
            MemberInfo member = node.Member?.Member;
            if (member is FieldInfo field)
            {
                if (!TryGetParent(node, targetIndex, out object parent) && !field.IsStatic)
                {
                    return false;
                }

                return node.Member.ValueReader(field.IsStatic ? null : parent, out value);
            }

            if (member is PropertyInfo property)
            {
                MethodInfo getter = property.GetGetMethod(true);
                if (getter == null || (!TryGetParent(node, targetIndex, out object parent) && !getter.IsStatic))
                {
                    return false;
                }

                MemberEntry entry = node.Member;
                if (!guardedGetter.TryRead(entry.ValueReader, getter.IsStatic ? null : parent, entry.GetterKey, out object read))
                {
                    fault = entry.GetterFault;
                    return false;
                }

                value = read;
                return true;
            }

            SerializedProperty serialized = node.SerializedProperty;
            if (serialized != null && targetIndex == 0 && node.Kind != PropertyKind.RectPart)
            {
                return TryReadSerialized(serialized, out value);
            }

            return false;
        }

        /// <summary>
        /// Writes a reflected member on target <paramref name="targetIndex"/>, writing a struct owner back up the chain, also when the setter
        /// throws or ends the GUI event: a boxed struct parent keeps what the setter changed, as a class parent does. Project code runs.
        /// </summary>
        public static bool TrySetValue(QuetzProperty node, int targetIndex, object value)
        {
            MemberInfo member = node.Member?.Member;
            if (member == null || !TryGetOwners(node, targetIndex, out FieldInfo[] chain, out object[] owners))
            {
                return false;
            }

            object parent = owners[chain.Length];
            FieldInfo field = member as FieldInfo;
            MethodInfo setter = (member as PropertyInfo)?.GetSetMethod(true);
            if (field != null ? field.IsInitOnly || field.IsLiteral : setter == null)
            {
                return false;
            }

            try
            {
                if (field != null)
                {
                    field.SetValue(field.IsStatic ? null : parent, value);
                }
                else
                {
                    setter.Invoke(setter.IsStatic ? null : parent, new[] { value });
                }
            }
            finally
            {
                WriteBack(chain, owners);
            }

            return true;
        }

        /// <summary>
        /// Runs <paramref name="call"/> on the live parent of the node on target <paramref name="targetIndex"/> (a button, an OnValueChanged
        /// handler); a struct parent is a boxed copy, so it is written back up the chain afterwards, also when the call throws or ends the
        /// GUI event. Project code runs.
        /// </summary>
        public static bool TryInvokeOnParent(QuetzProperty node, int targetIndex, Action<object> call)
        {
            if (!TryGetOwners(node, targetIndex, out FieldInfo[] chain, out object[] owners))
            {
                return false;
            }

            try
            {
                call(owners[chain.Length]);
            }
            finally
            {
                WriteBack(chain, owners);
            }

            return true;
        }

        /// <summary>The objects from the target down to the node's parent: owners[0] is the target, owners[chain.Length] the parent.</summary>
        private static bool TryGetOwners(QuetzProperty node, int targetIndex, out FieldInfo[] chain, out object[] owners)
        {
            owners = null;
            chain = GetChain(node);
            UnityEngine.Object[] targets = node.Tree.Targets;
            if (chain == null || targetIndex < 0 || targetIndex >= targets.Length || targets[targetIndex] == null)
            {
                return false;
            }

            owners = new object[chain.Length + 1];
            owners[0] = targets[targetIndex];
            for (int i = 0; i < chain.Length; i++)
            {
                owners[i + 1] = chain[i].GetValue(owners[i]);
                if (owners[i + 1] == null)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A boxed struct owner was changed, not the live one: write each struct back into its own owner, up to the first class.</summary>
        private static void WriteBack(FieldInfo[] chain, object[] owners)
        {
            for (int i = chain.Length - 1; i >= 0; i--)
            {
                if (!chain[i].FieldType.IsValueType)
                {
                    break;
                }

                chain[i].SetValue(owners[i], owners[i + 1]);
            }
        }

        /// <summary>The nearest ancestor that is a member, not a group; null for a root member.</summary>
        public static QuetzProperty OwnerOf(QuetzProperty node)
        {
            QuetzProperty current = node.Parent;
            while (current != null && current.Kind == PropertyKind.Group)
            {
                current = current.Parent;
            }

            return current;
        }

        private static ExpressionReader<object> GetParentReader(QuetzProperty node)
        {
            if (node.ParentReaderResolved)
            {
                return node.ParentReader;
            }

            node.ParentReaderResolved = true;
            FieldInfo[] chain = GetChain(node);
            node.ParentReader = chain == null ? null : CompiledAccessors.ParentChain(chain);
            return node.ParentReader;
        }

        private static FieldInfo[] GetChain(QuetzProperty node)
        {
            if (node.ParentChainResolved)
            {
                return node.ParentChain;
            }

            node.ParentChainResolved = true;
            List<FieldInfo> steps = new List<FieldInfo>();
            for (QuetzProperty owner = OwnerOf(node); owner != null; owner = OwnerOf(owner))
            {
                if (!(owner.Member?.Member is FieldInfo field))
                {
                    node.ParentChain = null;
                    return null;
                }

                steps.Add(field);
            }

            steps.Reverse();
            node.ParentChain = steps.ToArray();
            return node.ParentChain;
        }

        /// <summary>
        /// A compiled property getter inside InvokeGuard through a delegate made once, so reading a [ShowInInspector] property on Layout
        /// allocates no closure. The operands are taken into locals before project code runs, so a reentrant read cannot change them.
        /// </summary>
        private sealed class GuardedGetter
        {
            private readonly Func<object> call;
            private ExpressionReader<object> reader;
            private object owner;

            public GuardedGetter()
            {
                call = Call;
            }

            public bool TryRead(ExpressionReader<object> getter, object instance, string key, out object value)
            {
                reader = getter;
                owner = instance;
                bool succeeded = InvokeGuard.TryGet(call, key, out value);
                reader = null;
                owner = null;
                return succeeded;
            }

            private object Call()
            {
                ExpressionReader<object> read = reader;
                object instance = owner;
                read(instance, out object value);
                return value;
            }
        }

        private static bool TryReadSerialized(SerializedProperty property, out object value)
        {
            value = null;
            switch (property.propertyType)
            {
                case SerializedPropertyType.Integer:
                    value = property.longValue;
                    return true;
                case SerializedPropertyType.Boolean:
                    value = property.boolValue;
                    return true;
                case SerializedPropertyType.Float:
                    value = property.doubleValue;
                    return true;
                case SerializedPropertyType.String:
                    value = property.stringValue;
                    return true;
                case SerializedPropertyType.ObjectReference:
                    value = property.objectReferenceValue;
                    return true;
                case SerializedPropertyType.Enum:
                    value = property.intValue;
                    return true;
            }

            try
            {
                value = property.boxedValue;
                return true;
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is NotSupportedException || exception is ArgumentException)
            {
                // Unity cannot box every property type; the value is informational only.
                return false;
            }
        }
    }
}