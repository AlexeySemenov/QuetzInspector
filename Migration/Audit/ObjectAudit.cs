using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// The objects level: loads each prefab and ScriptableObject asset, and opens each scene additively, to count what Unity itself
    /// reports missing - scripts, object references, managed-reference types and prefabs. Never saves; scenes it opened are closed
    /// without saving, and memory is released in batches. Main thread only.
    /// </summary>
    internal static class ObjectAudit
    {
        private const int UnloadBudget = 256;
        private const int SceneWeight = 32;
        private const int MaxDetails = 10;
        private const int MaxFailureFindings = 50;
        private const string ComponentListName = "m_Component";

        // Array element types that cannot hold an object reference, so their arrays are skipped instead of walked element by element.
        private static readonly HashSet<string> PlainElementTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "int", "unsigned int", "float", "double", "bool", "char", "string", "long", "unsigned long", "long long", "unsigned long long", "short",
            "unsigned short", "UInt8", "SInt8", "UInt16", "SInt16", "UInt32", "SInt32", "UInt64", "SInt64", "Enum", "Vector2", "Vector3", "Vector4",
            "Vector2f", "Vector3f", "Vector4f", "Vector2Int", "Vector3Int", "Quaternion", "Quaternionf", "Color", "ColorRGBA", "Color32", "Rect", "Rectf",
            "RectInt", "Bounds", "AABB", "BoundsInt", "Matrix4x4", "Matrix4x4f", "Hash128", "AnimationCurve", "Gradient", "LayerMask", "BitField"
        };

        /// <summary>Fills the section; false when <paramref name="progress"/> cancelled. Scenes in the list are opened only when includeScenes is set.</summary>
        public static bool Run(IReadOnlyList<AuditObjectTarget> targets, bool includeScenes, AuditObjectsSection section, Func<float, string, bool> progress,
            List<MigrationFinding> findings)
        {
            section.captured = true;
            section.scenesIncluded = includeScenes;
            SceneSetup[] setup = EditorSceneManager.GetSceneManagerSetup();
            Scene active = SceneManager.GetActiveScene();
            int budget = 0;
            int failures = 0;
            try
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    AuditObjectTarget target = targets[i];
                    if (target.Kind == AuditObjectKinds.Scene && !includeScenes)
                    {
                        continue;
                    }

                    if (progress != null && !progress(targets.Count > 0 ? (float)i / targets.Count : 1f, target.Path))
                    {
                        return false;
                    }

                    AuditObjectFile file = target.Kind == AuditObjectKinds.Scene ? InspectScene(target, out string failure) : InspectAsset(target, out failure);
                    Add(section, file);
                    if (!file.loaded)
                    {
                        failures++;
                        if (failures <= MaxFailureFindings)
                        {
                            findings.Add(MigrationFinding.Warning(target.Kind == AuditObjectKinds.Scene ? AuditFindingCodes.SceneOpenFailed : AuditFindingCodes.ObjectLoadFailed,
                                AuditCategories.Objects, $"Unity loaded nothing from the file{(string.IsNullOrEmpty(failure) ? "." : ": " + failure)}", target.Path));
                        }
                    }

                    budget += target.Kind == AuditObjectKinds.Scene ? SceneWeight : 1;
                    if (budget >= UnloadBudget)
                    {
                        EditorUtility.UnloadUnusedAssetsImmediate();
                        budget = 0;
                    }
                }
            }
            finally
            {
                RestoreScenes(setup, active, findings);
                EditorUtility.UnloadUnusedAssetsImmediate();
            }

            return true;
        }

        private static void Add(AuditObjectsSection section, AuditObjectFile file)
        {
            section.files.Add(file);
            section.filesInspected++;
            section.objectsInspected += file.objects;
            section.missingScripts += file.missingScripts;
            section.missingReferences += file.missingReferences;
            section.missingTypes += file.missingTypes;
            section.missingPrefabs += file.missingPrefabs;
            if (!file.loaded)
            {
                section.loadFailures++;
            }
        }

        // A separate method, so the loaded objects are unreachable once it returns and the next unload can release them.
        private static AuditObjectFile InspectAsset(AuditObjectTarget target, out string failure)
        {
            AuditObjectFile file = new AuditObjectFile { path = target.Path, kind = target.Kind };
            failure = string.Empty;
            Object[] objects;
            try
            {
                objects = AssetDatabase.LoadAllAssetsAtPath(target.AssetDatabasePath);
            }
            catch (Exception exception) when (IsUnityFailure(exception))
            {
                failure = exception.Message;
                return file;
            }

            if (objects == null || objects.Length == 0)
            {
                return file;
            }

            file.loaded = true;
            foreach (Object item in objects)
            {
                if (item == null)
                {
                    // A prefab's missing-script components are counted on their GameObjects; an asset's object without its script is this.
                    if (target.Kind == AuditObjectKinds.Asset)
                    {
                        file.missingScripts++;
                        AddDetail(file, "an object whose script cannot be loaded");
                    }

                    continue;
                }

                file.objects++;
                Inspect(item, file);
            }

            return file;
        }

        private static AuditObjectFile InspectScene(AuditObjectTarget target, out string failure)
        {
            AuditObjectFile file = new AuditObjectFile { path = target.Path, kind = target.Kind };
            failure = string.Empty;
            Scene existing = SceneManager.GetSceneByPath(target.AssetDatabasePath);
            bool wasListed = existing.IsValid();
            bool wasLoaded = wasListed && existing.isLoaded;
            Scene scene = existing;
            if (!wasLoaded)
            {
                try
                {
                    scene = EditorSceneManager.OpenScene(target.AssetDatabasePath, OpenSceneMode.Additive);
                }
                catch (Exception exception) when (IsUnityFailure(exception))
                {
                    failure = exception.Message;
                    return file;
                }
            }

            try
            {
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    return file;
                }

                file.loaded = true;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    foreach (Transform transform in root.GetComponentsInChildren<Transform>(true))
                    {
                        GameObject gameObject = transform.gameObject;
                        file.objects++;
                        Inspect(gameObject, file);
                        foreach (Component component in gameObject.GetComponents<Component>())
                        {
                            if (component != null)
                            {
                                file.objects++;
                                Inspect(component, file);
                            }
                        }
                    }
                }
            }
            finally
            {
                if (!wasLoaded && scene.IsValid())
                {
                    EditorSceneManager.CloseScene(scene, !wasListed);
                }
            }

            return file;
        }

        private static void Inspect(Object item, AuditObjectFile file)
        {
            try
            {
                GameObject gameObject = item as GameObject;
                if (gameObject != null)
                {
                    int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(gameObject);
                    if (missing > 0)
                    {
                        file.missingScripts += missing;
                        AddDetail(file, $"{gameObject.name}: {missing} missing script(s)");
                    }

                    if (PrefabUtility.IsPrefabAssetMissing(gameObject))
                    {
                        file.missingPrefabs++;
                        AddDetail(file, $"{gameObject.name}: missing prefab");
                    }
                }

                InspectProperties(item, gameObject != null, file);
                if (item is MonoBehaviour || item is ScriptableObject)
                {
                    InspectManagedReferences(item, file);
                }
            }
            catch (Exception exception) when (IsUnityFailure(exception))
            {
                AddDetail(file, $"{item.name} ({item.GetType().Name}) cannot be inspected: {exception.Message}");
            }
        }

        // Walks every serialized property, hidden ones included; a GameObject's component list is skipped, because a component with
        // a missing script reads there as a missing reference and is already counted as a missing script.
        private static void InspectProperties(Object item, bool isGameObject, AuditObjectFile file)
        {
            using (SerializedObject serialized = new SerializedObject(item))
            {
                SerializedProperty property = serialized.GetIterator();
                bool enter = true;
                while (property.Next(enter))
                {
                    enter = false;
                    if (property.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        if (property.objectReferenceInstanceIDValue != 0 && property.objectReferenceValue == null)
                        {
                            file.missingReferences++;
                            AddDetail(file, $"{item.name} ({item.GetType().Name}): {property.propertyPath}");
                        }

                        continue;
                    }

                    if (isGameObject && property.depth == 0 && property.name == ComponentListName)
                    {
                        continue;
                    }

                    enter = ShouldEnter(property);
                }
            }
        }

        private static bool ShouldEnter(SerializedProperty property)
        {
            switch (property.propertyType)
            {
                case SerializedPropertyType.Generic:
                    if (property.isArray)
                    {
                        return property.arraySize > 0 && !PlainElementTypes.Contains(property.arrayElementType);
                    }

                    return property.hasChildren;
                case SerializedPropertyType.ManagedReference:
                case SerializedPropertyType.ExposedReference:
                    return property.hasChildren;
                default:
                    return false;
            }
        }

        private static void InspectManagedReferences(Object item, AuditObjectFile file)
        {
            if (!SerializationUtility.HasManagedReferencesWithMissingTypes(item))
            {
                return;
            }

            ManagedReferenceMissingType[] missing = SerializationUtility.GetManagedReferencesWithMissingTypes(item);
            file.missingTypes += missing.Length;
            foreach (ManagedReferenceMissingType type in missing)
            {
                string typeName = string.IsNullOrEmpty(type.namespaceName) ? type.className : type.namespaceName + "." + type.className;
                AddDetail(file, $"{item.name}: missing type {type.assemblyName} {typeName} (rid {type.referenceId})");
            }
        }

        private static void AddDetail(AuditObjectFile file, string detail)
        {
            if (file.details.Count < MaxDetails)
            {
                file.details.Add(detail);
            }
        }

        // Puts the active scene back and, when the open scenes still differ, restores the setup taken before the first scene opened.
        private static void RestoreScenes(SceneSetup[] setup, Scene active, List<MigrationFinding> findings)
        {
            if (active.IsValid() && active.isLoaded && SceneManager.GetActiveScene() != active)
            {
                SceneManager.SetActiveScene(active);
            }

            if (SameSetup(setup, EditorSceneManager.GetSceneManagerSetup()))
            {
                return;
            }

            foreach (SceneSetup scene in setup)
            {
                if (string.IsNullOrEmpty(scene.path))
                {
                    findings.Add(MigrationFinding.Warning(AuditFindingCodes.SceneSetupRestoreFailed, AuditCategories.Objects,
                        "The open scenes changed during the audit and include an unsaved scene, so they were not restored; check the Hierarchy."));
                    return;
                }
            }

            try
            {
                EditorSceneManager.RestoreSceneManagerSetup(setup);
            }
            catch (Exception exception) when (IsUnityFailure(exception))
            {
                findings.Add(MigrationFinding.Warning(AuditFindingCodes.SceneSetupRestoreFailed, AuditCategories.Objects,
                    $"The open scenes could not be restored: {exception.Message}"));
            }
        }

        private static bool SameSetup(SceneSetup[] before, SceneSetup[] after)
        {
            if (before.Length != after.Length)
            {
                return false;
            }

            for (int i = 0; i < before.Length; i++)
            {
                if (!string.Equals(before[i].path, after[i].path, StringComparison.Ordinal) || before[i].isLoaded != after[i].isLoaded ||
                    before[i].isActive != after[i].isActive)
                {
                    return false;
                }
            }

            return true;
        }

        // What Unity's asset, scene and serialization APIs throw for a broken or unloadable file.
        private static bool IsUnityFailure(Exception exception)
        {
            return exception is ArgumentException || exception is InvalidOperationException || exception is NullReferenceException ||
                   exception is UnityException || exception is MissingReferenceException || exception is System.IO.IOException;
        }
    }
}