using System;
using PD.QuetzInspector.Editor.Values;

namespace PD.QuetzInspector.Editor
{
    /// <summary>Reads and writes the value of a property across every inspected target.</summary>
    public abstract class QuetzValueEntry
    {
        protected QuetzValueEntry(QuetzProperty property)
        {
            Property = property;
        }

        public QuetzProperty Property { get; }

        public abstract int ValueCount { get; }

        public abstract Type BaseValueType { get; }

        public abstract Type TypeOfValue { get; }

        public abstract bool IsMixed { get; }

        public object WeakSmartValue
        {
            get => GetWeakValue(0);
            set
            {
                // OnValueChanged runs once, after every target was written.
                using (ValueChangeTracker.Batch(Property))
                {
                    for (int i = 0; i < ValueCount; i++)
                    {
                        SetWeakValue(i, value);
                    }
                }
            }
        }

        public abstract object GetWeakValue(int index);

        public abstract void SetWeakValue(int index, object value);
    }

    /// <summary>Typed access to a property value; <see cref="SmartValue"/> is the first target's value.</summary>
    public abstract class QuetzValueEntry<T> : QuetzValueEntry
    {
        protected QuetzValueEntry(QuetzProperty property) : base(property)
        {
        }

        public T SmartValue
        {
            get => GetValue(0);
            set
            {
                // OnValueChanged runs once, after every target was written.
                using (ValueChangeTracker.Batch(Property))
                {
                    for (int i = 0; i < ValueCount; i++)
                    {
                        SetValue(i, value);
                    }
                }
            }
        }

        public abstract T GetValue(int index);

        public abstract void SetValue(int index, T value);

        public override object GetWeakValue(int index)
        {
            return GetValue(index);
        }

        public override void SetWeakValue(int index, object value)
        {
            SetValue(index, (T)value);
        }
    }
}