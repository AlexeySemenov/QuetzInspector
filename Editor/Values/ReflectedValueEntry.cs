using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Tree;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>
    /// The value entry of a [ShowInInspector] member Unity does not serialize. Reading runs the getter on the live parent of each target;
    /// writing a different value queues the setter through <see cref="ReflectedWriter"/> (Decisions.md, K8), so it runs after the event's
    /// pending writes were applied.
    /// </summary>
    internal sealed class ReflectedValueEntry<T> : QuetzValueEntry<T>
    {
        public ReflectedValueEntry(QuetzProperty property) : base(property)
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
            return PropertyPathWalker.TryGetValue(Property, index, out object value) && value is T typed ? typed : default;
        }

        public override void SetValue(int index, T value)
        {
            if (Property.Tree.IsDisposed || index < 0 || index >= ValueCount)
            {
                return;
            }

            if (PropertyPathWalker.TryGetValue(Property, index, out object current) && current is T live)
            {
                if (!typeof(T).IsValueType && ReferenceEquals(live, value) || EqualityComparer<T>.Default.Equals(live, value))
                {
                    return;
                }
            }

            ReflectedWriter.Enqueue(Property, index, value);
        }
    }
}