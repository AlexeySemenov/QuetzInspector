using System;
using PD.QuetzInspector.Editor.Unity;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    // GUI state changes only through these scopes. Plain statics are restored in every Dispose; layout-group ends and EndProperty are
    // skipped while an ExitGUIException unwinds (Unity's own GUI.Scope rule). A default-constructed scope restores nothing.

    /// <summary>One node's block: a GUIStyle.none vertical group, so children's margins propagate (the 3 px inset rule).</summary>
    internal readonly struct NodeBlock : IDisposable
    {
        /// <summary>Valid on Repaint: the node's whole block, decorators included.</summary>
        public readonly Rect Rect;

        private readonly bool active;

        private NodeBlock(Rect rect)
        {
            Rect = rect;
            active = true;
        }

        public static NodeBlock Begin()
        {
            return new NodeBlock(EditorGUILayout.BeginVertical(GUIStyle.none));
        }

        public void Dispose()
        {
            if (active && !UnityInternals.GuiIsExiting)
            {
                EditorGUILayout.EndVertical();
            }
        }
    }

    /// <summary>A vertical group with the given style and options (HorizontalGroup columns, InlineProperty content).</summary>
    internal readonly struct VerticalBlock : IDisposable
    {
        public readonly Rect Rect;

        private readonly bool active;

        private VerticalBlock(Rect rect)
        {
            Rect = rect;
            active = true;
        }

        public static VerticalBlock Begin(GUIStyle style, params GUILayoutOption[] options)
        {
            return new VerticalBlock(EditorGUILayout.BeginVertical(style ?? GUIStyle.none, options));
        }

        public void Dispose()
        {
            if (active && !UnityInternals.GuiIsExiting)
            {
                EditorGUILayout.EndVertical();
            }
        }
    }

    /// <summary>A GUIStyle.none horizontal group, or one with the given style.</summary>
    internal readonly struct HorizontalBlock : IDisposable
    {
        public readonly Rect Rect;

        private readonly bool active;

        private HorizontalBlock(Rect rect)
        {
            Rect = rect;
            active = true;
        }

        public static HorizontalBlock Begin(GUIStyle style, params GUILayoutOption[] options)
        {
            return new HorizontalBlock(EditorGUILayout.BeginHorizontal(style ?? GUIStyle.none, options));
        }

        public void Dispose()
        {
            if (active && !UnityInternals.GuiIsExiting)
            {
                EditorGUILayout.EndHorizontal();
            }
        }
    }

    /// <summary>GUI.enabled &amp;= the given value for the scope.</summary>
    internal readonly struct EnabledScope : IDisposable
    {
        private readonly bool previous;
        private readonly bool active;

        public EnabledScope(bool enabled)
        {
            previous = GUI.enabled;
            active = true;
            GUI.enabled = previous && enabled;
        }

        public void Dispose()
        {
            if (active)
            {
                GUI.enabled = previous;
            }
        }
    }

    /// <summary>GUI.enabled = true for the scope: a foldout stays clickable inside a disabled member (Q35).</summary>
    internal readonly struct ForceEnabledScope : IDisposable
    {
        private readonly bool previous;
        private readonly bool active;

        public ForceEnabledScope(bool force)
        {
            previous = GUI.enabled;
            active = force;
            if (force)
            {
                GUI.enabled = true;
            }
        }

        public void Dispose()
        {
            if (active)
            {
                GUI.enabled = previous;
            }
        }
    }

    internal readonly struct LabelWidthScope : IDisposable
    {
        private readonly float previous;
        private readonly bool active;

        public LabelWidthScope(float width)
        {
            previous = EditorGUIUtility.labelWidth;
            active = true;
            EditorGUIUtility.labelWidth = width;
        }

        public void Dispose()
        {
            if (active)
            {
                EditorGUIUtility.labelWidth = previous;
            }
        }
    }

    internal readonly struct FieldWidthScope : IDisposable
    {
        private readonly float previous;
        private readonly bool active;

        public FieldWidthScope(float width)
        {
            previous = EditorGUIUtility.fieldWidth;
            active = true;
            EditorGUIUtility.fieldWidth = width;
        }

        public void Dispose()
        {
            if (active)
            {
                EditorGUIUtility.fieldWidth = previous;
            }
        }
    }

    /// <summary>EditorGUI.indentLevel set (or moved by a delta) for the scope.</summary>
    internal readonly struct IndentScope : IDisposable
    {
        private readonly int previous;
        private readonly bool active;

        private IndentScope(int level)
        {
            previous = EditorGUI.indentLevel;
            active = true;
            EditorGUI.indentLevel = level;
        }

        public static IndentScope Set(int level)
        {
            return new IndentScope(level);
        }

        public static IndentScope Add(int delta)
        {
            return new IndentScope(EditorGUI.indentLevel + delta);
        }

        public void Dispose()
        {
            if (active)
            {
                EditorGUI.indentLevel = previous;
            }
        }
    }

    /// <summary>
    /// DrawContext.HeldIndent for the scope: Add when an InlineProperty resets the indent level its lists still count, Clear inside a list
    /// element. No-op outside a draw.
    /// </summary>
    internal readonly struct HeldIndentScope : IDisposable
    {
        private readonly DrawContext context;
        private readonly int previous;

        private HeldIndentScope(DrawContext context, int held)
        {
            this.context = context;
            previous = context != null ? context.HeldIndent : 0;
            if (context != null)
            {
                context.HeldIndent = held;
            }
        }

        /// <summary>The indent level a list is drawn at, with the levels an enclosing InlineProperty reset (Decisions.md, L21).</summary>
        public static int ListDepth(int indentLevel)
        {
            DrawContext context = DrawContext.Current;
            return indentLevel + (context != null ? context.HeldIndent : 0);
        }

        public static HeldIndentScope Add(int levels)
        {
            DrawContext context = DrawContext.Current;
            return new HeldIndentScope(context, (context != null ? context.HeldIndent : 0) + levels);
        }

        public static HeldIndentScope Clear()
        {
            return new HeldIndentScope(DrawContext.Current, 0);
        }

        public void Dispose()
        {
            if (context != null)
            {
                context.HeldIndent = previous;
            }
        }
    }

    /// <summary>EditorGUI.showMixedValue for the scope; 2022.3 has no EditorGUI.MixedValueScope.</summary>
    internal readonly struct MixedValueScope : IDisposable
    {
        private readonly bool previous;
        private readonly bool active;

        public MixedValueScope(bool mixed)
        {
            previous = EditorGUI.showMixedValue;
            active = true;
            EditorGUI.showMixedValue = mixed;
        }

        public void Dispose()
        {
            if (active)
            {
                EditorGUI.showMixedValue = previous;
            }
        }
    }

    /// <summary>BeginProperty/EndProperty: prefab bold, the override bar and Unity's context menu for the rect.</summary>
    internal readonly struct PropertyScope : IDisposable
    {
        public readonly GUIContent Label;

        private readonly bool active;

        public PropertyScope(Rect rect, GUIContent label, SerializedProperty property)
        {
            Label = EditorGUI.BeginProperty(rect, label, property);
            active = true;
        }

        public void Dispose()
        {
            if (active && !UnityInternals.GuiIsExiting)
            {
                EditorGUI.EndProperty();
            }
        }
    }

    internal readonly struct ColorScope : IDisposable
    {
        private readonly Color previous;
        private readonly bool active;

        public ColorScope(Color color)
        {
            previous = GUI.color;
            active = true;
            GUI.color = color;
        }

        public void Dispose()
        {
            if (active)
            {
                GUI.color = previous;
            }
        }
    }

    /// <summary>How a nested IMGUI editor starts (Decisions.md, K30): with the host's state, or with Odin's state for a boxed or a foldout inline editor.</summary>
    internal enum NestedEditorStart
    {
        Host,
        Boxed,
        Foldout
    }

    /// <summary>
    /// The whole editor GUI state a nested IMGUI editor can change (label and field width, indent, GUI.enabled, the three GUI colours, hierarchy
    /// and wide mode), restored as one when the scope ends. A boxed start resets the widths to Unity's defaults (150 and 50 with hierarchy mode
    /// off), the indent to 0 and both modes to off; a foldout start turns wide mode off and keeps the rest; GUI.enabled and the colours stay the
    /// host's.
    /// </summary>
    internal readonly struct EditorStateScope : IDisposable
    {
        private readonly float labelWidth;
        private readonly float fieldWidth;
        private readonly int indent;
        private readonly bool enabled;
        private readonly Color color;
        private readonly Color contentColor;
        private readonly Color backgroundColor;
        private readonly bool hierarchyMode;
        private readonly bool wideMode;
        private readonly bool active;

        public EditorStateScope(NestedEditorStart start)
        {
            labelWidth = EditorGUIUtility.labelWidth;
            fieldWidth = EditorGUIUtility.fieldWidth;
            indent = EditorGUI.indentLevel;
            enabled = GUI.enabled;
            color = GUI.color;
            contentColor = GUI.contentColor;
            backgroundColor = GUI.backgroundColor;
            hierarchyMode = EditorGUIUtility.hierarchyMode;
            wideMode = EditorGUIUtility.wideMode;
            active = true;
            switch (start)
            {
                case NestedEditorStart.Boxed:
                    EditorGUIUtility.hierarchyMode = false;
                    EditorGUIUtility.wideMode = false;
                    EditorGUIUtility.labelWidth = 0f;
                    EditorGUIUtility.fieldWidth = 0f;
                    EditorGUI.indentLevel = 0;
                    break;
                case NestedEditorStart.Foldout:
                    EditorGUIUtility.wideMode = false;
                    break;
            }
        }

        public void Dispose()
        {
            if (!active)
            {
                return;
            }

            EditorGUIUtility.hierarchyMode = hierarchyMode;
            EditorGUIUtility.wideMode = wideMode;
            EditorGUIUtility.labelWidth = labelWidth;
            EditorGUIUtility.fieldWidth = fieldWidth;
            EditorGUI.indentLevel = indent;
            GUI.enabled = enabled;
            GUI.color = color;
            GUI.contentColor = contentColor;
            GUI.backgroundColor = backgroundColor;
        }
    }

    internal readonly struct HierarchyModeScope : IDisposable
    {
        private readonly bool previous;
        private readonly bool active;

        public HierarchyModeScope(bool hierarchyMode)
        {
            previous = EditorGUIUtility.hierarchyMode;
            active = true;
            EditorGUIUtility.hierarchyMode = hierarchyMode;
        }

        public void Dispose()
        {
            if (active)
            {
                EditorGUIUtility.hierarchyMode = previous;
            }
        }
    }
}