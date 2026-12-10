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

    /// <summary>EditorGUIUtility.wideMode for the scope: Unity's multi-field controls keep their fields on the label's row.</summary>
    internal readonly struct WideModeScope : IDisposable
    {
        private readonly bool previous;
        private readonly bool active;

        public WideModeScope(bool wideMode)
        {
            previous = EditorGUIUtility.wideMode;
            active = true;
            EditorGUIUtility.wideMode = wideMode;
        }

        public void Dispose()
        {
            if (active)
            {
                EditorGUIUtility.wideMode = previous;
            }
        }
    }
}