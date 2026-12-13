using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>The kind of slot a list's elements are: a row only goes to a list of the same kind (Decisions.md, K38).</summary>
    internal enum RowSlot
    {
        Value,
        Object,
        Reference
    }

    /// <summary>
    /// What one walk over a row finds on one target (Decisions.md, K38): what tells whether the row is still the same at the drop, and what decides
    /// where it may land. A managed reference is entered once, so a graph that holds itself ends (on 2022.3 Unity's own iterator never does).
    /// </summary>
    internal sealed class RowFacts
    {
        private RowFacts()
        {
        }

        public RowSlot Slot { get; private set; }

        /// <summary>The list's length on this target.</summary>
        public int Size { get; private set; }

        /// <summary>Every value in the row, the data of its managed references included, which contentHash of the element leaves out.</summary>
        public int Hash { get; private set; }

        /// <summary>The object of a row of Unity objects; null for none, for a missing one and for any other row.</summary>
        public Object Object { get; private set; }

        /// <summary>The runtime type of a managed-reference row; null for a null reference and for any other row.</summary>
        public Type InstanceType { get; private set; }

        /// <summary>The row is an object or an instance: a list that takes it has one element more that is not null.</summary>
        public bool HoldsInstance => Object != null || InstanceType != null;

        /// <summary>The ids of the row's managed references, its own included.</summary>
        public HashSet<long> ReferenceIds { get; } = new HashSet<long>();

        /// <summary>The row is, or holds, a null reference, which is also what Unity answers for a reference of a missing type.</summary>
        public bool HoldsNullReference { get; private set; }

        /// <summary>The row is, or holds, an object that is not an asset: no asset can keep it.</summary>
        public bool HoldsSceneObject { get; private set; }

        /// <summary>The scene of those objects; an object that lives in no scene counts as the target's.</summary>
        public Scene Scene { get; private set; }

        /// <summary>Those objects live in more than one scene.</summary>
        public bool SeveralScenes { get; private set; }

        /// <summary>The asset file the row's object is a sub-asset of; null when it is not one.</summary>
        public string SubAssetPath { get; private set; }

        /// <summary>
        /// The row's object is a sub-asset in the file of the target itself: the project may destroy it once the list no longer holds it, so the
        /// list keeps the row.
        /// </summary>
        public bool BelongsToTarget { get; private set; }

        /// <summary>Reads element <paramref name="index"/> of the list at <paramref name="listPath"/> of <paramref name="target"/>; null when there is none.</summary>
        public static RowFacts Read(Object target, string listPath, int index)
        {
            using (SerializedObject owner = new SerializedObject(target))
            {
                return Read(owner, target, listPath, index);
            }
        }

        /// <summary>
        /// Whether an element of the list from <paramref name="first"/> on holds, or may hold, a reference of a missing type on any target. Unity
        /// keeps its data only while the element keeps its index (D18), so no row may go in above it or leave from above it.
        /// </summary>
        public static bool AnyMissing(QuetzPropertyTree tree, string listPath, int first)
        {
            Object[] targets = tree.Targets;
            for (int i = 0; i < targets.Length; i++)
            {
                if (!SerializationUtility.HasManagedReferencesWithMissingTypes(targets[i]))
                {
                    continue;
                }

                using (SerializedObject owner = new SerializedObject(targets[i]))
                {
                    int index = first;
                    for (RowFacts facts = Read(owner, targets[i], listPath, index); facts != null; facts = Read(owner, targets[i], listPath, ++index))
                    {
                        if (tree.MissingTypes.MayHoldMissing(i, targets[i], RowPaths.Element(listPath, index), facts.HoldsNullReference))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        /// <summary>Whether the row, the list's length and the object it holds are still what they were.</summary>
        public bool Matches(RowFacts later)
        {
            return later != null && later.Size == Size && later.Hash == Hash && ReferenceEquals(later.Object, Object) && later.InstanceType == InstanceType;
        }

        /// <summary>The scene an object lives in; an invalid one for an asset or a ScriptableObject.</summary>
        public static Scene SceneOf(Object target)
        {
            if (target is Component component)
            {
                return component.gameObject.scene;
            }

            return target is GameObject gameObject ? gameObject.scene : default;
        }

        private static RowFacts Read(SerializedObject owner, Object target, string listPath, int index)
        {
            SerializedProperty list = owner.FindProperty(listPath);
            if (list == null || !list.isArray || index < 0 || index >= list.arraySize)
            {
                return null;
            }

            RowFacts facts = new RowFacts { Size = list.arraySize };
            SerializedProperty element = list.GetArrayElementAtIndex(index);
            switch (element.propertyType)
            {
                case SerializedPropertyType.ObjectReference:
                    facts.Slot = RowSlot.Object;
                    facts.ReadObject(element.objectReferenceValue, target);
                    break;
                case SerializedPropertyType.ManagedReference:
                    facts.Slot = RowSlot.Reference;
                    facts.InstanceType = element.managedReferenceValue?.GetType();
                    break;
            }

            facts.Walk(element, target);
            return facts;
        }

        private void ReadObject(Object value, Object target)
        {
            if (value == null)
            {
                return;
            }

            Object = value;
            if (!EditorUtility.IsPersistent(value) || value is GameObject || value is Component || AssetDatabase.IsMainAsset(value))
            {
                return;
            }

            string path = AssetDatabase.GetAssetPath(value);
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            SubAssetPath = path;
            BelongsToTarget = AssetDatabase.GetAssetPath(target) == path;
        }

        private void Walk(SerializedProperty element, Object target)
        {
            SerializedProperty iterator = element.Copy();
            SerializedProperty end = element.GetEndProperty(true);
            int hash = 17;
            bool enter;
            do
            {
                if (SerializedProperty.EqualContents(iterator, end))
                {
                    break;
                }

                switch (iterator.propertyType)
                {
                    case SerializedPropertyType.ManagedReference:
                        long id = iterator.managedReferenceId;
                        hash = unchecked(hash * 31 + id.GetHashCode());
                        HoldsNullReference |= id < 0;
                        enter = id >= 0 && ReferenceIds.Add(id);
                        break;
                    case SerializedPropertyType.Generic:
                    case SerializedPropertyType.ExposedReference:
                        enter = true;
                        break;
                    default:
                        hash = unchecked(hash * 31 + (int)iterator.contentHash);
                        enter = false;
                        if (iterator.propertyType == SerializedPropertyType.ObjectReference)
                        {
                            NoteScene(iterator.objectReferenceValue, target);
                        }

                        break;
                }
            }
            while (iterator.Next(enter));
            Hash = hash;
        }

        private void NoteScene(Object held, Object target)
        {
            if (held == null || EditorUtility.IsPersistent(held))
            {
                return;
            }

            Scene scene = SceneOf(held);
            if (!scene.IsValid())
            {
                scene = SceneOf(target);
            }

            SeveralScenes |= HoldsSceneObject && scene != Scene;
            HoldsSceneObject = true;
            Scene = scene;
        }
    }
}