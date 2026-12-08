using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace PD.QuetzParityFixtures.Editor
{
    // An IMGUI Unity drawer: a leaf the inspector hands to Unity (Decisions.md Q05).
    [CustomPropertyDrawer(typeof(QuetzBehaviourFixture.UnityDrawn))]
    public sealed class QuetzUnityDrawnDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.PropertyField(position, property.FindPropertyRelative(nameof(QuetzBehaviourFixture.UnityDrawn.value)), label);
        }
    }

    // A Unity drawer with no IMGUI implementation, like Cinemachine 3's NoiseSettings drawer (Decisions.md Q26).
    [CustomPropertyDrawer(typeof(QuetzToolkitDrawerFixture.ToolkitOnly))]
    public sealed class QuetzToolkitOnlyDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            return new PropertyField(property.FindPropertyRelative(nameof(QuetzToolkitDrawerFixture.ToolkitOnly.value)), "Toolkit Value");
        }
    }
}