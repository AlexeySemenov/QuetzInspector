using System;
using System.Collections.Generic;
using System.Reflection;
using PD.QuetzInspector.Editor.Activation;

namespace PD.QuetzInspector.Editor.Tree
{
    internal enum PathStepKind
    {
        Field,
        Element
    }

    /// <summary>
    /// One step from a target object towards a node: a serialized field, or an element of the array or List&lt;T&gt; the step before it read.
    /// A sequence of steps is a shape: compiled reads are keyed by it, so every element of a list shares one compile, and the element
    /// indices are passed in per call (CompiledAccessors).
    /// </summary>
    internal readonly struct PathStep : IEquatable<PathStep>
    {
        public readonly PathStepKind Kind;

        /// <summary>The field of a field step; null for an element step.</summary>
        public readonly FieldInfo Field;

        /// <summary>The array or List&lt;T&gt; type an element step indexes into; null for a field step.</summary>
        public readonly Type CollectionType;

        /// <summary>The type the step reads: the field's type, or the collection's element type.</summary>
        public readonly Type ValueType;

        private PathStep(PathStepKind kind, FieldInfo field, Type collectionType, Type valueType)
        {
            Kind = kind;
            Field = field;
            CollectionType = collectionType;
            ValueType = valueType;
        }

        public static PathStep ForField(FieldInfo field)
        {
            return new PathStep(PathStepKind.Field, field, null, field.FieldType);
        }

        /// <summary>An element of <paramref name="collectionType"/>; null element type when it is neither an array nor a List&lt;T&gt;.</summary>
        public static PathStep ForElement(Type collectionType)
        {
            return new PathStep(PathStepKind.Element, null, collectionType, InspectorFeatureScanner.GetCollectionElementType(collectionType));
        }

        public bool IsElement => Kind == PathStepKind.Element;

        /// <summary>The number of element steps in <paramref name="steps"/>: the length of the index array its reads take.</summary>
        public static int CountElements(PathStep[] steps)
        {
            int count = 0;
            if (steps == null)
            {
                return 0;
            }

            foreach (PathStep step in steps)
            {
                if (step.IsElement)
                {
                    count++;
                }
            }

            return count;
        }

        public bool Equals(PathStep other)
        {
            return Kind == other.Kind && Field == other.Field && CollectionType == other.CollectionType;
        }

        public override bool Equals(object obj)
        {
            return obj is PathStep other && Equals(other);
        }

        public override int GetHashCode()
        {
            return unchecked(((int)Kind * 397) ^ (Field != null ? Field.GetHashCode() : 0) ^ (CollectionType != null ? CollectionType.GetHashCode() * 31 : 0));
        }
    }

    /// <summary>A step sequence compared element by element, the key of a compiled read.</summary>
    internal readonly struct PathShape : IEquatable<PathShape>
    {
        private readonly PathStep[] steps;
        private readonly int hash;

        public PathShape(PathStep[] steps)
        {
            this.steps = steps ?? Array.Empty<PathStep>();
            int value = 17;
            foreach (PathStep step in this.steps)
            {
                value = unchecked(value * 31 + step.GetHashCode());
            }

            hash = value;
        }

        public bool Equals(PathShape other)
        {
            PathStep[] mine = steps ?? Array.Empty<PathStep>();
            PathStep[] theirs = other.steps ?? Array.Empty<PathStep>();
            if (mine.Length != theirs.Length)
            {
                return false;
            }

            for (int i = 0; i < mine.Length; i++)
            {
                if (!mine[i].Equals(theirs[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public override bool Equals(object obj)
        {
            return obj is PathShape other && Equals(other);
        }

        public override int GetHashCode()
        {
            return hash;
        }
    }

    /// <summary>The steps from a target to a node's parent or value, and the element indices those steps take, in order.</summary>
    internal sealed class NodePath
    {
        public static readonly int[] NoIndices = new int[0];

        public readonly PathStep[] Steps;
        public readonly int[] Indices;

        public NodePath(PathStep[] steps, int[] indices)
        {
            Steps = steps;
            Indices = indices ?? NoIndices;
        }

        /// <summary>The steps from <paramref name="steps"/> plus their indices, read from a list of (step, index) built leaf first.</summary>
        public static NodePath FromReversed(List<PathStep> steps, List<int> indices)
        {
            steps.Reverse();
            indices.Reverse();
            return new NodePath(steps.ToArray(), indices.Count == 0 ? NoIndices : indices.ToArray());
        }
    }
}