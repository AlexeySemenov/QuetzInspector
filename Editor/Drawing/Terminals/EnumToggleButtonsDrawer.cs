using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// EnumToggleButtons (Decisions.md, Q20, D10), one per node: one toggle button per named value (composites and None included, InspectorName
    /// honoured), in rows of max(1, floor(W / widest)) buttons, W the value column (the whole row under HideLabel) from the block width of the
    /// previous Repaint (GUILayout has none during Layout) and widest the widest name's width with the label style (its text + 2 px: Odin's
    /// fixture and game dumps bracket the margin between 0.3 and 3.5 px on both versions). The row count is decided on Layout and kept for the
    /// other events of the frame: in a HorizontalGroup column the label width, and so W, can differ between Layout and Repaint, and GUILayout
    /// throws when a Repaint asks for more rows than its Layout reserved. Each row is a field row, so n rows are 18 n + 2 (n - 1) px; the label
    /// sits in the first. A button is pressed when the value equals it, or for flags when all its bits are set (None at 0); a click sets a
    /// plain value, and for flags clears the button's bits when all are set and sets them otherwise (None sets 0), written to every target.
    /// Mixed targets press nothing; a flags click on them decides once, clearing only when every target holds all the button's bits, and
    /// applies that to each target's own value, which keeps its other and unnamed bits. Unnamed bits are kept; drawing never writes.
    /// </summary>
    internal sealed class EnumToggleButtonsDrawer : DrawerLink
    {
        private static readonly Dictionary<Type, float> widest = new Dictionary<Type, float>();
        private static readonly GUIContent buttonText = new GUIContent();
        private static bool widestProSkin;
        private static Rect[] rows = new Rect[4];

        private int layoutPerRow;

        /// <summary>The link for an enum with EnumToggleButtons, or null.</summary>
        public static EnumToggleButtonsDrawer Create(QuetzProperty node)
        {
            return Applies(node) ? new EnumToggleButtonsDrawer() : null;
        }

        /// <summary>Whether the member is drawn by this terminal: an enum with EnumToggleButtons.</summary>
        public static bool Applies(QuetzProperty node)
        {
            return node.ValueType != null && node.ValueType.IsEnum && node.Member != null && node.Member.HasAttribute<EnumToggleButtonsAttribute>();
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            Type type = node.ValueType;
            if (type == null || !type.IsEnum)
            {
                QuetzLayout.FieldRow(QuetzLayout.LineHeight);
                return true;
            }

            EnumControls.NamedValues(type, out long[] values, out string[] names, out bool flags);
            bool labelled = label != null && label != GUIContent.none && !string.IsNullOrEmpty(label.text);
            if (Event.current.type == EventType.Layout || layoutPerRow <= 0)
            {
                layoutPerRow = PerRow(node, type, names, labelled);
            }

            int perRow = layoutPerRow;
            int rowCount = Mathf.Max(1, (values.Length + perRow - 1) / perRow);
            if (rows.Length < rowCount)
            {
                rows = new Rect[rowCount];
            }

            for (int r = 0; r < rowCount; r++)
            {
                rows[r] = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
            }

            Rect all = Rect.MinMaxRect(rows[0].xMin, rows[0].yMin, rows[0].xMax, rows[rowCount - 1].yMax);
            SerializedProperty property = node.Kind == PropertyKind.Reflected ? null : node.SerializedProperty;
            object[] reflected = node.State.ReflectedValues;
            long value = property != null ? property.longValue : EnumControls.ValueOf(reflected != null && reflected.Length > 0 ? reflected[0] : null);
            bool mixed = property != null ? property.hasMultipleDifferentValues : node.State.IsMixed;
            int clicked = -1;
            if (property != null)
            {
                using (PropertyScope scope = new PropertyScope(all, label, property))
                {
                    clicked = DrawButtons(rowCount, perRow, values, names, flags, value, mixed, labelled ? scope.Label : null);
                }
            }
            else
            {
                clicked = DrawButtons(rowCount, perRow, values, names, flags, value, mixed, labelled ? label : null);
            }

            if (clicked >= 0)
            {
                Write(node, property, type, values[clicked], flags, value, mixed, reflected);
            }

            return true;
        }

        private static void Write(QuetzProperty node, SerializedProperty property, Type type, long bits, bool flags, long value, bool mixed, object[] reflected)
        {
            if (flags && bits != 0 && mixed)
            {
                ToggleEachTarget(node, property, type, bits, reflected);
                return;
            }

            long picked = !flags ? bits : bits == 0 ? 0 : EnumControls.Toggle(value, bits);
            if (picked == value && !mixed)
            {
                return;
            }

            if (property != null)
            {
                // longValue, as EnumControls: intValue clamps a uint enum above int.MaxValue to 0.
                property.longValue = picked;
                ValueChangeTracker.MarkChanged(node);
            }
            else if (node.State.Editable)
            {
                ReflectedWriter.Enqueue(node, -1, Enum.ToObject(type, picked));
            }
        }

        /// <summary>A flags click on targets holding different values: cleared on each only when every target holds all the bits, else set on each.</summary>
        private static void ToggleEachTarget(QuetzProperty node, SerializedProperty property, Type type, long bits, object[] reflected)
        {
            if (property != null)
            {
                if (EnumControls.ToggleFlagsPerTarget(node.Tree, property.propertyPath, bits))
                {
                    ValueChangeTracker.MarkChanged(node);
                }

                return;
            }

            if (!node.State.Editable || reflected == null)
            {
                return;
            }

            bool clear = true;
            for (int i = 0; i < reflected.Length; i++)
            {
                clear &= (EnumControls.ValueOf(reflected[i]) & bits) == bits;
            }

            for (int i = 0; i < reflected.Length; i++)
            {
                long own = EnumControls.ValueOf(reflected[i]);
                long next = clear ? own & ~bits : own | bits;
                if (next != own)
                {
                    ReflectedWriter.Enqueue(node, i, Enum.ToObject(type, next));
                }
            }
        }

        private static int PerRow(QuetzProperty node, Type type, string[] names, bool labelled)
        {
            float block = node.State.LastBlockWidth > 0f ? node.State.LastBlockWidth : QuetzLayout.FallbackBlockWidth;
            float column = labelled ? block - QuetzLayout.ValueOffset : block;
            float button = Widest(type, names);
            return button > 0f ? Mathf.Max(1, Mathf.FloorToInt(column / button)) : Mathf.Max(1, names.Length);
        }

        /// <summary>The widest name with the label style, cached per enum type and skin.</summary>
        private static float Widest(Type type, string[] names)
        {
            if (widestProSkin != EditorGUIUtility.isProSkin)
            {
                widest.Clear();
                widestProSkin = EditorGUIUtility.isProSkin;
            }

            if (widest.TryGetValue(type, out float width))
            {
                return width;
            }

            width = 0f;
            for (int i = 0; i < names.Length; i++)
            {
                buttonText.text = names[i];
                width = Mathf.Max(width, EditorStyles.label.CalcSize(buttonText).x);
            }

            buttonText.text = string.Empty;
            widest.Add(type, width);
            return width;
        }

        /// <summary>The label in the first row and the buttons over the value columns; the index of a clicked button, or -1.</summary>
        private static int DrawButtons(int rowCount, int perRow, long[] values, string[] names, bool flags, long value, bool mixed, GUIContent label)
        {
            if (label != null)
            {
                EditorGUI.PrefixLabel(rows[0], label);
            }

            int clicked = -1;
            using (IndentScope.Set(0))
            {
                for (int r = 0; r < rowCount; r++)
                {
                    Rect row = rows[r];
                    float x = label != null ? QuetzLayout.ValueX(row) : row.x;
                    float width = Mathf.Max(0f, row.xMax - x);
                    int first = r * perRow;
                    int inRow = Mathf.Min(perRow, values.Length - first);
                    for (int i = 0; i < inRow; i++)
                    {
                        int index = first + i;
                        float left = Mathf.Round(x + width * i / inRow);
                        float right = Mathf.Round(x + width * (i + 1) / inRow);
                        Rect cell = new Rect(left, row.y, right - left, row.height);
                        long bits = values[index];
                        bool pressed = !mixed && (!flags ? value == bits : bits == 0 ? value == 0 : (value & bits) == bits);
                        buttonText.text = names[index];
                        EditorGUI.BeginChangeCheck();
                        GUI.Toggle(cell, pressed, buttonText, Style(i, inRow));
                        if (EditorGUI.EndChangeCheck())
                        {
                            clicked = index;
                        }
                    }
                }
            }

            buttonText.text = string.Empty;
            return clicked;
        }

        private static GUIStyle Style(int index, int count)
        {
            if (count == 1)
            {
                return EditorStyles.miniButton;
            }

            return index == 0 ? EditorStyles.miniButtonLeft : index == count - 1 ? EditorStyles.miniButtonRight : EditorStyles.miniButtonMid;
        }
    }
}