#if !ODIN_INSPECTOR
using System;
using System.Globalization;
using PD.QuetzInspector;
using PD.QuetzInspector.Editor;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzParityFixtures.Editor
{
    // Compiles the editor API forms that migrated projects use, in the shapes the code transfer leaves them in. Nothing here
    // is registered or drawn: the editor has no CustomEditor attribute, and no fixture field uses the wrapper type or the
    // attribute the drawers handle. With Odin installed the file is empty, because the code transfer rewrites these forms.
    public sealed class QuetzEditorApiFixtureEditor : QuetzEditor
    {
        private static readonly Type[] CreatableTypes = { typeof(QuetzApiPointsAttribute), typeof(QuetzEditorApiFixtureEditor) };

        protected override void OnEnable()
        {
            base.OnEnable();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
        }

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            if (!QuetzEditorGUI.ToolbarButton(SdfIconType.Plus, false))
            {
                return;
            }

            QuetzEditorGUI.ShowDropdown<Type>(GUILayoutUtility.GetLastRect(), "Create Config", CreatableTypes, GetDisplayName, OnPicked);
        }

        private static string GetDisplayName(Type type)
        {
            return type.Name;
        }

        private void OnPicked(Type type)
        {
            Repaint();
        }
    }

    [Serializable]
    public struct QuetzApiReference<T> where T : UnityEngine.Object
    {
        public string path;
    }

    public sealed class QuetzApiReferenceDrawer<T> : QuetzValueDrawer<QuetzApiReference<T>> where T : UnityEngine.Object
    {
        private SerializedObject owner;

        protected override void Initialize()
        {
            owner = Property.Tree.UnitySerializedObject;
        }

        protected override void DrawPropertyLayout(GUIContent label)
        {
            QuetzApiReference<T> value = ValueEntry.SmartValue;
            string suffix = owner != null && owner.isEditingMultipleObjects ? " (several)" : string.Empty;
            EditorGUILayout.LabelField(label, new GUIContent(value.path + suffix));
            CallNextDrawer(label);
        }
    }

    [AttributeUsage(AttributeTargets.Field)]
    public sealed class QuetzApiPointsAttribute : Attribute
    {
    }

    public sealed class QuetzApiPointsDrawer : QuetzAttributeDrawer<QuetzApiPointsAttribute, int>
    {
        protected override void DrawPropertyLayout(GUIContent label)
        {
            int targets = Property.Tree.WeakTargets.Count;
            if (ValueEntry.SmartValue < 0)
            {
                ValueEntry.SmartValue = 0;
            }

            EditorGUILayout.LabelField(label, new GUIContent(targets.ToString(CultureInfo.InvariantCulture)));
            CallNextDrawer(label);
        }
    }
}
#endif