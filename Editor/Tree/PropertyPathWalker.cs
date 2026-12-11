using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Tree
{
    /// <summary>
    /// Reaches the live objects behind a node, per target: the steps from the root object to the node's owner (PathStep: fields, and an
    /// element of a list for a node inside one), group nodes skipped. An element node's parent is its list's parent, the object that declares
    /// the list, so an expression on a list resolves as on its other members. Reads go through readers compiled once per step sequence
    /// (CompiledAccessors), so Layout runs no reflection; a struct step reads a boxed copy. The write path walks the steps, and a write into a
    /// struct writes it back up the chain, into a list's slot for a struct element. boxedValue is never used to reach a live object: it returns
    /// a copy. The steps and the bound reader are cached on the node.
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

        /// <summary>The steps from a target to the node's parent (group nodes skipped); null when one owner is not a field.</summary>
        public static NodePath ParentPath(QuetzProperty node)
        {
            return GetPath(node);
        }

        /// <summary>
        /// The steps from a target to the node's own value: its parent's steps, then its field, then the element index for an element node;
        /// null when the node is not a serialized field or an element of one.
        /// </summary>
        public static NodePath ValuePath(QuetzProperty node)
        {
            NodePath parent = GetPath(node);
            QuetzProperty member = node.ElementOf ?? node;
            if (parent == null || !(member.Member?.Member is FieldInfo field))
            {
                return null;
            }

            bool element = node.ElementOf != null;
            if (element && member.ValueType == null)
            {
                return null;
            }

            PathStep[] steps = new PathStep[parent.Steps.Length + (element ? 2 : 1)];
            Array.Copy(parent.Steps, steps, parent.Steps.Length);
            steps[parent.Steps.Length] = PathStep.ForField(field);
            if (!element)
            {
                return new NodePath(steps, parent.Indices);
            }

            steps[steps.Length - 1] = PathStep.ForElement(member.ValueType);
            int[] indices = new int[parent.Indices.Length + 1];
            Array.Copy(parent.Indices, indices, parent.Indices.Length);
            indices[indices.Length - 1] = node.ElementIndex;
            return new NodePath(steps, indices);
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
            if (node.ElementOf != null)
            {
                return member is FieldInfo && TryGetElement(node, targetIndex, out value);
            }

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
            if (member == null || node.ElementOf != null || !TryGetOwners(node, targetIndex, out NodePath path, out object[] owners))
            {
                return false;
            }

            object parent = owners[path.Steps.Length];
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
                WriteBack(path, owners);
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
            if (!TryGetOwners(node, targetIndex, out NodePath path, out object[] owners))
            {
                return false;
            }

            try
            {
                call(owners[path.Steps.Length]);
            }
            finally
            {
                WriteBack(path, owners);
            }

            return true;
        }

        /// <summary>The objects from the target down to the node's parent: owners[0] is the target, owners[path.Steps.Length] the parent.</summary>
        private static bool TryGetOwners(QuetzProperty node, int targetIndex, out NodePath path, out object[] owners)
        {
            owners = null;
            path = GetPath(node);
            UnityEngine.Object[] targets = node.Tree.Targets;
            if (path == null || targetIndex < 0 || targetIndex >= targets.Length || targets[targetIndex] == null)
            {
                return false;
            }

            PathStep[] steps = path.Steps;
            owners = new object[steps.Length + 1];
            owners[0] = targets[targetIndex];
            int element = 0;
            for (int i = 0; i < steps.Length; i++)
            {
                if (steps[i].IsElement)
                {
                    int index = path.Indices[element++];
                    if (!(owners[i] is IList list) || index < 0 || index >= list.Count)
                    {
                        return false;
                    }

                    owners[i + 1] = list[index];
                }
                else
                {
                    owners[i + 1] = steps[i].Field.GetValue(owners[i]);
                }

                if (owners[i + 1] == null)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// A boxed struct owner was changed, not the live one: write each struct back into its own owner (a field, or a list's slot), up to the
        /// first class.
        /// </summary>
        private static void WriteBack(NodePath path, object[] owners)
        {
            PathStep[] steps = path.Steps;
            int element = PathStep.CountElements(steps);
            for (int i = steps.Length - 1; i >= 0; i--)
            {
                if (steps[i].IsElement)
                {
                    element--;
                }

                if (steps[i].ValueType == null || !steps[i].ValueType.IsValueType)
                {
                    break;
                }

                if (steps[i].IsElement)
                {
                    if (owners[i] is IList list)
                    {
                        list[path.Indices[element]] = owners[i + 1];
                    }
                }
                else
                {
                    steps[i].Field.SetValue(owners[i], owners[i + 1]);
                }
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
            NodePath path = GetPath(node);
            node.ParentReader = path == null ? null : CompiledAccessors.Bind(CompiledAccessors.Parent(path.Steps), path.Indices);
            return node.ParentReader;
        }

        private static NodePath GetPath(QuetzProperty node)
        {
            if (node.ParentPathResolved)
            {
                return node.ParentPath;
            }

            node.ParentPathResolved = true;
            node.ParentPath = BuildPath(node);
            return node.ParentPath;
        }

        /// <summary>The steps from a target to the node's parent; an element node's parent is its list's parent.</summary>
        private static NodePath BuildPath(QuetzProperty node)
        {
            QuetzProperty start = node.ElementOf ?? node;
            List<PathStep> steps = new List<PathStep>();
            List<int> indices = new List<int>();
            for (QuetzProperty owner = OwnerOf(start); owner != null; owner = OwnerOf(owner))
            {
                if (owner.ElementOf != null)
                {
                    if (owner.ElementOf.ValueType == null)
                    {
                        return null;
                    }

                    steps.Add(PathStep.ForElement(owner.ElementOf.ValueType));
                    indices.Add(owner.ElementIndex);
                    continue;
                }

                if (!(owner.Member?.Member is FieldInfo field))
                {
                    return null;
                }

                steps.Add(PathStep.ForField(field));
            }

            return NodePath.FromReversed(steps, indices);
        }

        /// <summary>Element <see cref="QuetzProperty.ElementIndex"/> of the node's list on one target, boxed for a struct element.</summary>
        private static bool TryGetElement(QuetzProperty node, int targetIndex, out object value)
        {
            value = null;
            QuetzProperty list = node.ElementOf;
            FieldInfo field = (FieldInfo)list.Member.Member;
            if (!TryGetParent(node, targetIndex, out object parent) && !field.IsStatic)
            {
                return false;
            }

            if (!list.Member.ValueReader(field.IsStatic ? null : parent, out object collection) || !(collection is IList items) || node.ElementIndex >= items.Count)
            {
                return false;
            }

            value = items[node.ElementIndex];
            return true;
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