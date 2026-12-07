using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor
{
    /// <summary>One member in a <see cref="QuetzPropertyTree"/>.</summary>
    public sealed class QuetzProperty
    {
        private readonly List<QuetzProperty> children = new List<QuetzProperty>();
        private readonly Attribute[] attributes;

        internal QuetzProperty(QuetzPropertyTree tree, QuetzProperty parent, string name, string path, int index, Attribute[] attributes, SerializedProperty serializedProperty)
        {
            Tree = tree;
            Parent = parent;
            Name = name;
            Path = path;
            Index = index;
            this.attributes = attributes ?? Array.Empty<Attribute>();
            SerializedProperty = serializedProperty;
        }

        public QuetzPropertyTree Tree { get; }

        public QuetzProperty Parent { get; }

        public IReadOnlyList<QuetzProperty> Children => children;

        public string Name { get; }

        public string Path { get; }

        public GUIContent Label { get; internal set; }

        public int Index { get; }

        public QuetzValueEntry ValueEntry { get; internal set; }

        public IReadOnlyList<Attribute> Attributes => attributes;

        public SerializedProperty SerializedProperty { get; }

        public T GetAttribute<T>() where T : Attribute
        {
            foreach (Attribute attribute in attributes)
            {
                if (attribute is T typed)
                {
                    return typed;
                }
            }

            return null;
        }
    }
}