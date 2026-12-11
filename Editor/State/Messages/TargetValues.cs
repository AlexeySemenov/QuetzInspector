using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.State.Messages
{
    /// <summary>
    /// A node's value per target for its validators, read without project code where it can: a serialized member or list element through
    /// one reader compiled from the target object down the steps to its value (numbers as doubles and vector components into a reused array,
    /// struct owners read in place, so nothing is boxed; the element indices passed in), a reflected member from the values Layout already
    /// read (State.ReflectedValues), Unity objects by reference with Unity's null check.
    /// </summary>
    internal sealed class TargetValues
    {
        private readonly QuetzProperty node;
        private readonly bool reflected;
        private NodePath path;
        private bool pathResolved;
        private IndexedReader<double> number;
        private IndexedVectorReader vector;
        private IndexedReader<Object> unityObject;
        private IndexedReader<string> text;
        private IndexedReader<object> value;
        private bool numberResolved;
        private bool vectorResolved;
        private bool objectResolved;
        private bool textResolved;
        private bool valueResolved;

        public TargetValues(QuetzProperty node)
        {
            this.node = node;
            reflected = node.Kind == PropertyKind.Reflected;
        }

        public int TargetCount => node.Tree.Targets.Length;

        /// <summary>The live object that declares the member on target <paramref name="target"/> (a boxed copy for a struct parent).</summary>
        public bool TryParent(int target, out object parent)
        {
            return PropertyPathWalker.TryGetParent(node, target, out parent);
        }

        public bool TryNumber(int target, out double read)
        {
            read = 0d;
            if (reflected)
            {
                return TryReflected(target, out object boxed) && ToDouble(boxed, out read);
            }

            if (!numberResolved)
            {
                numberResolved = true;
                number = Path() != null ? CompiledAccessors.NumberAt(path.Steps) : null;
            }

            return number != null && TryTarget(target, out Object owner) && number(owner, path.Indices, out read);
        }

        /// <summary>Fills <paramref name="components"/> (length 4) with the x y z w components; false when the value cannot be read.</summary>
        public bool TryVector(int target, double[] components)
        {
            if (reflected)
            {
                return TryReflected(target, out object boxed) && ToComponents(boxed, components);
            }

            if (!vectorResolved)
            {
                vectorResolved = true;
                vector = Path() != null ? CompiledAccessors.VectorAt(path.Steps) : null;
            }

            return vector != null && TryTarget(target, out Object owner) && vector(owner, path.Indices, components);
        }

        /// <summary>A Unity object reference; <paramref name="read"/> is null for a null or missing reference (Unity's null check).</summary>
        public bool TryObject(int target, out Object read)
        {
            read = null;
            if (reflected)
            {
                if (!TryReflected(target, out object boxed))
                {
                    return false;
                }

                Object reference = boxed as Object;
                read = reference != null ? reference : null;
                return true;
            }

            if (!objectResolved)
            {
                objectResolved = true;
                unityObject = Path() != null ? CompiledAccessors.UnityObjectAt(path.Steps) : null;
            }

            if (unityObject == null || !TryTarget(target, out Object owner) || !unityObject(owner, path.Indices, out Object stored))
            {
                return false;
            }

            read = stored != null ? stored : null;
            return true;
        }

        public bool TryText(int target, out string read)
        {
            read = null;
            if (reflected)
            {
                if (!TryReflected(target, out object boxed))
                {
                    return false;
                }

                read = boxed as string;
                return true;
            }

            if (!textResolved)
            {
                textResolved = true;
                text = Path() != null ? CompiledAccessors.TextAt(path.Steps) : null;
            }

            return text != null && TryTarget(target, out Object owner) && text(owner, path.Indices, out read);
        }

        /// <summary>Any member's value as an object (boxed for a value type): Required on another reference type, a validator's argument.</summary>
        public bool TryReference(int target, out object read)
        {
            read = null;
            if (reflected)
            {
                return TryReflected(target, out read);
            }

            if (!valueResolved)
            {
                valueResolved = true;
                value = Path() != null ? CompiledAccessors.ValueAt(path.Steps) : null;
            }

            return value != null && TryTarget(target, out Object owner) && value(owner, path.Indices, out read);
        }

        /// <summary>The steps to the node's value, found once; null when the node is not a serialized field or an element of one.</summary>
        private NodePath Path()
        {
            if (!pathResolved)
            {
                pathResolved = true;
                path = PropertyPathWalker.ValuePath(node);
            }

            return path;
        }

        private bool TryTarget(int target, out Object owner)
        {
            Object[] targets = node.Tree.Targets;
            owner = target >= 0 && target < targets.Length ? targets[target] : null;
            return owner != null;
        }

        private bool TryReflected(int target, out object value)
        {
            object[] values = node.State.ReflectedValues;
            if (values == null || target < 0 || target >= values.Length)
            {
                value = null;
                return false;
            }

            value = values[target];
            return true;
        }

        private static bool ToDouble(object boxed, out double value)
        {
            switch (boxed)
            {
                case int whole:
                    value = whole;
                    return true;
                case float single:
                    value = single;
                    return true;
                case double real:
                    value = real;
                    return true;
                case long wide:
                    value = wide;
                    return true;
                case short small:
                    value = small;
                    return true;
                case byte octet:
                    value = octet;
                    return true;
                case sbyte signedOctet:
                    value = signedOctet;
                    return true;
                case ushort unsignedSmall:
                    value = unsignedSmall;
                    return true;
                case uint unsignedWhole:
                    value = unsignedWhole;
                    return true;
                case ulong unsignedWide:
                    value = unsignedWide;
                    return true;
                default:
                    value = 0d;
                    return false;
            }
        }

        private static bool ToComponents(object boxed, double[] components)
        {
            switch (boxed)
            {
                case Vector2 v2:
                    components[0] = v2.x;
                    components[1] = v2.y;
                    return true;
                case Vector3 v3:
                    components[0] = v3.x;
                    components[1] = v3.y;
                    components[2] = v3.z;
                    return true;
                case Vector4 v4:
                    components[0] = v4.x;
                    components[1] = v4.y;
                    components[2] = v4.z;
                    components[3] = v4.w;
                    return true;
                case Vector2Int i2:
                    components[0] = i2.x;
                    components[1] = i2.y;
                    return true;
                case Vector3Int i3:
                    components[0] = i3.x;
                    components[1] = i3.y;
                    components[2] = i3.z;
                    return true;
                default:
                    return false;
            }
        }
    }
}