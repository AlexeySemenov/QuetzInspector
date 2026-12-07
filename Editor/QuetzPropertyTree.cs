using System;
using System.Collections.Generic;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor
{
    /// <summary>The members of the inspected objects, as Quetz draws them.</summary>
    public sealed class QuetzPropertyTree : IDisposable
    {
        private readonly List<QuetzProperty> rootProperties = new List<QuetzProperty>();
        private readonly object[] weakTargets;

        internal QuetzPropertyTree(SerializedObject serializedObject)
        {
            UnitySerializedObject = serializedObject;
            Object[] targets = serializedObject.targetObjects;
            weakTargets = new object[targets.Length];
            for (int i = 0; i < targets.Length; i++)
            {
                weakTargets[i] = targets[i];
            }
        }

        public SerializedObject UnitySerializedObject { get; }

        public IReadOnlyList<object> WeakTargets => weakTargets;

        public IReadOnlyList<QuetzProperty> RootProperties => rootProperties;

        internal bool IsDisposed { get; private set; }

        internal void Draw()
        {
            // The member pipeline lands in the next phase; meanwhile the tree draws what Unity would.
            UnitySerializedObject.UpdateIfRequiredOrScript();
            SerializedProperty iterator = UnitySerializedObject.GetIterator();
            bool enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                using (new EditorGUI.DisabledScope(iterator.propertyPath == "m_Script"))
                {
                    EditorGUILayout.PropertyField(iterator, true);
                }

                enterChildren = false;
            }

            UnitySerializedObject.ApplyModifiedProperties();
        }

        public void Dispose()
        {
            IsDisposed = true;
            rootProperties.Clear();
        }
    }
}