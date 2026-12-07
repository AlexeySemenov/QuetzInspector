using System.Collections.Generic;
using Sirenix.OdinInspector.Editor;
using UnityEngine;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// Records the label each value property is actually drawn with. Odin's cached InspectorProperty.Label holds the nice
    /// name; LabelText and HideLabel replace the label only on its way down the drawer chain. The probe drawer sits just
    /// above the value drawers, below attribute drawers, and stores the label it receives. It joins a drawer chain only
    /// while a dump is building trees, and it passes the label on unchanged.
    /// </summary>
    internal static class OdinLabelProbe
    {
        private static readonly Dictionary<InspectorProperty, Observation> observations = new Dictionary<InspectorProperty, Observation>();
        private static PropertyTree observedTree;

        public static bool IsActive { get; private set; }

        public static void Activate()
        {
            IsActive = true;
        }

        public static void Deactivate()
        {
            IsActive = false;
            observedTree = null;
            observations.Clear();
        }

        /// <summary>Starts observing <paramref name="tree"/>, dropping what was recorded for the previous one.</summary>
        public static void Observe(PropertyTree tree)
        {
            observedTree = tree;
            observations.Clear();
        }

        public static bool TryGetLabel(InspectorProperty property, out string text, out bool hidden)
        {
            if (observations.TryGetValue(property, out Observation observation))
            {
                text = observation.Text;
                hidden = observation.Hidden;
                return true;
            }

            text = null;
            hidden = false;
            return false;
        }

        internal static void Record(InspectorProperty property, GUIContent label)
        {
            if (property.Tree != observedTree)
            {
                return;
            }

            observations[property] = new Observation { Text = label?.text, Hidden = label == null };
        }

        private struct Observation
        {
            public string Text;
            public bool Hidden;
        }
    }

    /// <summary>The drawer behind <see cref="OdinLabelProbe"/>. Odin discovers it like any project drawer.</summary>
    [DrawerPriority(0, 0, 2)]
    public sealed class OdinLabelProbeDrawer<T> : OdinValueDrawer<T>
    {
        protected override bool CanDrawValueProperty(InspectorProperty property)
        {
            return OdinLabelProbe.IsActive;
        }

        protected override void DrawPropertyLayout(GUIContent label)
        {
            OdinLabelProbe.Record(Property, label);
            CallNextDrawer(label);
        }
    }
}