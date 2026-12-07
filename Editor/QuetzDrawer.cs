using System;
using UnityEngine;

namespace PD.QuetzInspector.Editor
{
    /// <summary>
    /// One link of a property's drawer chain. A drawer draws its part and calls <see cref="CallNextDrawer"/> to let the
    /// rest of the chain draw the value.
    /// </summary>
    public abstract class QuetzDrawer
    {
        private Func<GUIContent, bool> next;

        public QuetzProperty Property { get; private set; }

        internal void Setup(QuetzProperty property, Func<GUIContent, bool> nextDrawer)
        {
            Property = property;
            next = nextDrawer;
            Initialize();
        }

        internal void Draw(GUIContent label)
        {
            DrawPropertyLayout(label);
        }

        protected virtual void Initialize()
        {
        }

        protected virtual bool CanDrawProperty(QuetzProperty property)
        {
            return true;
        }

        protected virtual void DrawPropertyLayout(GUIContent label)
        {
            CallNextDrawer(label);
        }

        protected bool CallNextDrawer(GUIContent label)
        {
            return next != null && next(label);
        }
    }

    /// <summary>A drawer for every property whose value is of type <typeparamref name="T"/>; open generic subclasses are allowed.</summary>
    public abstract class QuetzValueDrawer<T> : QuetzDrawer
    {
        public QuetzValueEntry<T> ValueEntry => (QuetzValueEntry<T>)Property.ValueEntry;
    }

    /// <summary>A drawer for every property that carries <typeparamref name="TAttribute"/>.</summary>
    public abstract class QuetzAttributeDrawer<TAttribute> : QuetzDrawer where TAttribute : Attribute
    {
        public TAttribute Attribute => Property.GetAttribute<TAttribute>();
    }

    /// <summary>A drawer for every property of type <typeparamref name="TValue"/> that carries <typeparamref name="TAttribute"/>.</summary>
    public abstract class QuetzAttributeDrawer<TAttribute, TValue> : QuetzAttributeDrawer<TAttribute> where TAttribute : Attribute
    {
        public QuetzValueEntry<TValue> ValueEntry => (QuetzValueEntry<TValue>)Property.ValueEntry;
    }
}