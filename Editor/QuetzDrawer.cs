using System;
using PD.QuetzInspector.Editor.Drawing;
using UnityEngine;

namespace PD.QuetzInspector.Editor
{
    /// <summary>
    /// One link of a property's drawer chain. A drawer draws its part and calls <see cref="CallNextDrawer"/> to let the
    /// rest of the chain draw the value.
    /// </summary>
    public abstract class QuetzDrawer
    {
        private DrawerLink next;
        private Exception nested;

        public QuetzProperty Property { get; private set; }

        /// <summary>Binds the drawer to its node and the link after it, once per node, and lets it initialize.</summary>
        internal void Setup(QuetzProperty property, DrawerLink nextLink)
        {
            Property = property;
            next = nextLink;
            Initialize();
        }

        internal void Draw(GUIContent label)
        {
            nested = null;
            DrawPropertyLayout(label);
        }

        /// <summary>
        /// Whether <paramref name="exception"/> came up through <see cref="CallNextDrawer"/> from the rest of the chain rather than from
        /// the drawer's own code; answers once per draw.
        /// </summary>
        internal bool TakeNested(Exception exception)
        {
            bool passed = nested != null && ReferenceEquals(nested, exception);
            nested = null;
            return passed;
        }

        /// <summary>Asked once per node on a prototype instance before the drawer joins the node's chain.</summary>
        internal bool CanDraw(QuetzProperty property)
        {
            return CanDrawProperty(property);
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
            if (next == null || Property == null)
            {
                return false;
            }

            try
            {
                // Writes the drawer left pending through the SerializedProperty are applied first (Update would drop them); then a drawer
                // that changed the live object in place and set it dirty (a heal) is read again before the next link draws it.
                QuetzPropertyTree tree = Property.Tree;
                tree.ApplyIfModified();
                tree.ResyncIfFingerprintMoved();
                return next.Draw(Property, label ?? GUIContent.none);
            }
            catch (Exception exception) when (RecordNested(exception))
            {
                // Never reached: the filter only records, before the drawer's own handlers run, that the exception came from below.
                return false;
            }
        }

        private bool RecordNested(Exception exception)
        {
            nested = exception;
            return false;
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