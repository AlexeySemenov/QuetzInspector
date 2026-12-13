using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.ManagedReferences
{
    /// <summary>
    /// Copies a managed reference graph so no reference id is shared (Decisions.md, K29). Unity copies a managed reference by reference: an
    /// inserted or duplicated element, a grown list of composites and a boxedValue copy all keep the source's ids, and so does writing the
    /// managedReferenceValue the getter returns, which is the live instance (Spikes.md, SP3). The clone is a new instance of the source's
    /// runtime type per managed reference, filled by a SerializedProperty walk (boxedValue for leaves and for Generic subtrees without managed
    /// references); one new instance written to two slots keeps one id (SP3), so aliasing inside the copied graph is kept inside the copy only.
    /// Properties are found again by path at every step: a write can change the SerializedObject's layout under an open iterator.
    /// A row that moves to another list is copied whole (<see cref="TryCopy"/>, Decisions.md, K38): what the other callers leave at its default
    /// is a fault there, a class boxedValue refuses is copied child by child, and inside one object a reference keeps its instance.
    /// </summary>
    internal static class ManagedReferenceCloner
    {
        /// <summary>Unity's id of a null managed reference (ManagedReferenceUtility.RefIdNull); a slot whose type is missing reads it too (SP5).</summary>
        public const long NullId = -2L;

        /// <summary>
        /// Writes a copy of <paramref name="source"/> into <paramref name="destination"/> (a managed reference, or any property holding them);
        /// false with a reason when it cannot. The two must be different properties; nothing is applied.
        /// </summary>
        public static bool TryClone(SerializedProperty source, SerializedProperty destination, out string fault)
        {
            fault = null;
            if (source == null || destination == null)
            {
                fault = "no property";
                return false;
            }

            if (source.serializedObject == destination.serializedObject && source.propertyPath == destination.propertyPath)
            {
                fault = "a property cannot be cloned onto itself";
                return false;
            }

            return Run(source.serializedObject, source.propertyPath, destination.serializedObject, destination.propertyPath, new CopyPass(false, false), out fault);
        }

        /// <summary>
        /// Writes everything <paramref name="source"/> holds into <paramref name="destination"/>; false with a reason when anything would be lost.
        /// With <paramref name="keepInstances"/> (both in one object) a managed reference keeps its instance, its id and whoever shares it; else
        /// it is cloned. Nothing is applied, and a fault leaves the destination half written.
        /// </summary>
        public static bool TryCopy(SerializedProperty source, SerializedProperty destination, bool keepInstances, out string fault)
        {
            return Run(source.serializedObject, source.propertyPath, destination.serializedObject, destination.propertyPath, new CopyPass(true, keepInstances), out fault);
        }

        /// <summary>
        /// Writes a copy of each property at <paramref name="sourcePaths"/> into the one at the same place in <paramref name="destinationPaths"/>,
        /// with one clone map, so an instance two of the sources hold is one instance in their copies; false with a reason when a path has no
        /// property or a value cannot be cloned. Nothing is applied.
        /// </summary>
        public static bool TryCloneAll(SerializedObject source, IReadOnlyList<string> sourcePaths, SerializedObject destination,
            IReadOnlyList<string> destinationPaths, out string fault)
        {
            fault = null;
            try
            {
                CopyPass pass = new CopyPass(false, false);
                for (int i = 0; i < sourcePaths.Count; i++)
                {
                    if (!Copy(source, sourcePaths[i], destination, destinationPaths[i], pass, ref fault))
                    {
                        return false;
                    }
                }

                return true;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                fault = InvokeGuard.Describe(exception);
                return false;
            }
        }

        /// <summary>
        /// P4-C10: every managed reference inside <paramref name="copy"/> whose id is used elsewhere in the same host is replaced by its clone,
        /// target by target; a no-op when Unity already deep-copied. For a list, the elements are taken in order, and an id that an earlier
        /// element or anything outside the list holds marks the copy (Unity inserts a duplicate after its source). A single-target property is
        /// changed in place for the caller to apply; with several targets each target's own SerializedObject is changed and applied. A failure
        /// is logged once and leaves the copy as Unity made it.
        /// </summary>
        public static void DetachReferences(SerializedProperty copy)
        {
            if (copy == null)
            {
                return;
            }

            Object[] targets = copy.serializedObject.targetObjects;
            if (targets.Length <= 1)
            {
                Detach(copy.serializedObject, copy.propertyPath);
                return;
            }

            string path = copy.propertyPath;
            foreach (Object target in targets)
            {
                if (target == null)
                {
                    continue;
                }

                using (SerializedObject single = new SerializedObject(target))
                {
                    if (single.FindProperty(path) != null && Detach(single, path))
                    {
                        single.ApplyModifiedProperties();
                    }
                }
            }
        }

        /// <summary>True when something was replaced.</summary>
        private static bool Detach(SerializedObject owner, string path)
        {
            try
            {
                SerializedProperty copy = owner.FindProperty(path);
                if (copy == null || !HoldsReferences(copy))
                {
                    return false;
                }

                // Ids used outside the copy, each with the first path holding it: a source to clone from.
                Dictionary<long, string> taken = new Dictionary<long, string>();
                CollectIds(owner, path, taken);
                bool changed = false;
                string fault = null;
                if (copy.isArray && copy.propertyType != SerializedPropertyType.String)
                {
                    int size = copy.arraySize;
                    for (int i = 0; i < size; i++)
                    {
                        string element = ElementPath(path, i);
                        changed |= DetachWithin(owner, element, taken, ref fault);
                        AddIds(owner, element, taken);
                    }
                }
                else
                {
                    changed = DetachWithin(owner, path, taken, ref fault);
                }

                if (fault != null)
                {
                    InvokeGuard.LogOnce("detach:" + path, path + ": a copied managed reference was not detached (" + fault + "); it still shares its id.");
                }

                return changed;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                InvokeGuard.LogOnce("detach:" + path, path + ": a copied managed reference was not detached (" + InvokeGuard.Describe(exception) + "); it still shares its id.");
                return false;
            }
        }

        /// <summary>
        /// Replaces, top down, each managed reference inside the property at <paramref name="rootPath"/> whose id <paramref name="taken"/> holds by
        /// a clone of the property holding it there; one clone map for the root keeps the copy's own aliasing.
        /// </summary>
        private static bool DetachWithin(SerializedObject owner, string rootPath, Dictionary<long, string> taken, ref string fault)
        {
            List<string> replace = new List<string>();
            SerializedProperty root = owner.FindProperty(rootPath);
            if (root == null)
            {
                return false;
            }

            SerializedProperty iterator = root.Copy();
            SerializedProperty end = root.GetEndProperty(true);
            bool enter = true;
            bool first = true;
            while (first || iterator.Next(enter))
            {
                first = false;
                if (SerializedProperty.EqualContents(iterator, end))
                {
                    break;
                }

                enter = iterator.propertyType != SerializedPropertyType.String;
                if (iterator.propertyType == SerializedPropertyType.ManagedReference && taken.ContainsKey(iterator.managedReferenceId))
                {
                    // Its subtree is cloned with it.
                    replace.Add(iterator.propertyPath);
                    enter = false;
                }
            }

            bool changed = false;
            CopyPass pass = new CopyPass(false, false);
            foreach (string slotPath in replace)
            {
                SerializedProperty slot = owner.FindProperty(slotPath);
                if (slot == null || !taken.TryGetValue(slot.managedReferenceId, out string sourcePath))
                {
                    continue;
                }

                if (CloneReference(owner, sourcePath, owner, slotPath, pass, ref fault))
                {
                    changed = true;
                }
            }

            return changed;
        }

        private static bool Run(SerializedObject sourceOwner, string sourcePath, SerializedObject destinationOwner, string destinationPath, CopyPass pass, out string fault)
        {
            fault = null;
            try
            {
                return Copy(sourceOwner, sourcePath, destinationOwner, destinationPath, pass, ref fault);
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                fault = InvokeGuard.Describe(exception);
                return false;
            }
        }

        private static bool Copy(SerializedObject sourceOwner, string sourcePath, SerializedObject destinationOwner, string destinationPath,
            CopyPass pass, ref string fault)
        {
            SerializedProperty source = sourceOwner.FindProperty(sourcePath);
            SerializedProperty destination = destinationOwner.FindProperty(destinationPath);
            if (source == null || destination == null)
            {
                fault = fault ?? "no property at " + (source == null ? sourcePath : destinationPath);
                return false;
            }

            if (pass.Whole && source.propertyType != destination.propertyType)
            {
                fault = fault ?? destinationPath + " is a " + destination.propertyType + ", " + sourcePath + " a " + source.propertyType;
                return false;
            }

            if (source.propertyType == SerializedPropertyType.ManagedReference)
            {
                return CloneReference(sourceOwner, sourcePath, destinationOwner, destinationPath, pass, ref fault);
            }

            if (source.isArray && source.propertyType != SerializedPropertyType.String)
            {
                int size = source.arraySize;
                destination.arraySize = size;
                bool all = true;
                for (int i = 0; i < size; i++)
                {
                    all &= Copy(sourceOwner, ElementPath(sourcePath, i), destinationOwner, ElementPath(destinationPath, i), pass, ref fault);
                }

                return all;
            }

            if (source.propertyType == SerializedPropertyType.Generic && HoldsReferences(source))
            {
                return CopyChildren(sourceOwner, sourcePath, destinationOwner, destinationPath, pass, ref fault);
            }

            return pass.Whole ? CopyWhole(sourceOwner, sourcePath, destinationOwner, destinationPath, pass, ref fault) : CopyValue(source, destination, ref fault);
        }

        /// <summary>
        /// A property without managed references: written whole, then child by child when Unity refuses its type (a closed generic class on 2022.3)
        /// or the copy is not the same. An object reference has children too: they carry the id of an object whose file is gone, which every setter
        /// of the reference itself drops.
        /// </summary>
        private static bool CopyWhole(SerializedObject sourceOwner, string sourcePath, SerializedObject destinationOwner, string destinationPath,
            CopyPass pass, ref string fault)
        {
            string refused = null;
            if (CopyValue(sourceOwner.FindProperty(sourcePath), destinationOwner.FindProperty(destinationPath), ref refused) &&
                sourceOwner.FindProperty(sourcePath).contentHash == destinationOwner.FindProperty(destinationPath).contentHash)
            {
                return true;
            }

            SerializedProperty source = sourceOwner.FindProperty(sourcePath);
            if (source.hasChildren && source.propertyType != SerializedPropertyType.String)
            {
                return CopyChildren(sourceOwner, sourcePath, destinationOwner, destinationPath, pass, ref fault);
            }

            fault = fault ?? refused ?? sourcePath + " was not copied as it is";
            return false;
        }

        /// <summary>
        /// A new instance of the source's runtime type written to the destination, then filled from the source's fields; the source's own instance
        /// when the pass keeps instances.
        /// </summary>
        private static bool CloneReference(SerializedObject sourceOwner, string sourcePath, SerializedObject destinationOwner, string destinationPath,
            CopyPass pass, ref string fault)
        {
            SerializedProperty source = sourceOwner.FindProperty(sourcePath);
            SerializedProperty destination = destinationOwner.FindProperty(destinationPath);
            long id = source.managedReferenceId;
            if (id < 0)
            {
                if (pass.Whole && id != NullId)
                {
                    fault = fault ?? "the reference at " + sourcePath + " cannot be read";
                    return false;
                }

                destination.managedReferenceValue = null;
                return true;
            }

            if (pass.KeepInstances)
            {
                destination.managedReferenceValue = source.managedReferenceValue;
                return true;
            }

            if (pass.Clones.TryGetValue(id, out object made))
            {
                // Aliased inside the copy: one instance, one id.
                destination.managedReferenceValue = made;
                return true;
            }

            // The getter answers the live instance (SP3): read for its type only.
            Type type = source.managedReferenceValue?.GetType();
            if (type == null)
            {
                fault = fault ?? "the type of " + sourcePath + " does not load";
                return false;
            }

            object instance = Create(type);
            if (instance == null)
            {
                fault = fault ?? "no instance of " + type.Name;
                return false;
            }

            destination.managedReferenceValue = instance;
            pass.Clones.Add(id, instance);
            return CopyChildren(sourceOwner, sourcePath, destinationOwner, destinationPath, pass, ref fault);
        }

        /// <summary>Each direct child of the source into the destination's child of the same name; the names are read before any write.</summary>
        private static bool CopyChildren(SerializedObject sourceOwner, string sourcePath, SerializedObject destinationOwner, string destinationPath,
            CopyPass pass, ref string fault)
        {
            List<string> names = new List<string>();
            SerializedProperty source = sourceOwner.FindProperty(sourcePath);
            SerializedProperty child = source.Copy();
            SerializedProperty end = source.GetEndProperty(true);
            if (child.Next(true))
            {
                do
                {
                    if (SerializedProperty.EqualContents(child, end))
                    {
                        break;
                    }

                    names.Add(child.name);
                }
                while (child.Next(false));
            }

            bool all = true;
            foreach (string name in names)
            {
                if (!pass.Whole && destinationOwner.FindProperty(destinationPath + "." + name) == null)
                {
                    continue;
                }

                all &= Copy(sourceOwner, sourcePath + "." + name, destinationOwner, destinationPath + "." + name, pass, ref fault);
            }

            return all;
        }

        private static bool CopyValue(SerializedProperty source, SerializedProperty destination, ref string fault)
        {
            try
            {
                if (source.propertyType == SerializedPropertyType.ObjectReference)
                {
                    destination.objectReferenceValue = source.objectReferenceValue;
                }
                else
                {
                    destination.boxedValue = source.boxedValue;
                }

                return true;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                fault = fault ?? source.propertyPath + ": " + InvokeGuard.Describe(exception);
                return false;
            }
        }

        /// <summary>A new instance through a parameterless constructor of any access, else an uninitialized one (its fields are written next).</summary>
        private static object Create(Type type)
        {
            ConstructorInfo constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (constructor != null)
            {
                object instance = null;
                if (InvokeGuard.TryRunReported(() => instance = constructor.Invoke(null), "the constructor of " + type.Name) && instance != null)
                {
                    return instance;
                }
            }

            try
            {
                return FormatterServices.GetUninitializedObject(type);
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                return null;
            }
        }

        /// <summary>Whether the property is, or holds, a managed reference (a null one included).</summary>
        private static bool HoldsReferences(SerializedProperty property)
        {
            if (property.propertyType == SerializedPropertyType.ManagedReference)
            {
                return true;
            }

            if (property.propertyType != SerializedPropertyType.Generic)
            {
                return false;
            }

            SerializedProperty iterator = property.Copy();
            SerializedProperty end = property.GetEndProperty(true);
            bool enter = true;
            while (iterator.Next(enter))
            {
                if (SerializedProperty.EqualContents(iterator, end))
                {
                    break;
                }

                if (iterator.propertyType == SerializedPropertyType.ManagedReference)
                {
                    return true;
                }

                enter = iterator.propertyType != SerializedPropertyType.String;
            }

            return false;
        }

        /// <summary>Every managed reference id outside the property at <paramref name="path"/>, with the first path that holds it.</summary>
        private static void CollectIds(SerializedObject owner, string path, Dictionary<long, string> ids)
        {
            SerializedProperty iterator = owner.GetIterator();
            bool enter = true;
            while (iterator.Next(enter))
            {
                string current = iterator.propertyPath;
                if (current == path)
                {
                    // The copy's own subtree is skipped.
                    enter = false;
                    continue;
                }

                enter = iterator.propertyType != SerializedPropertyType.String;
                AddId(iterator, current, ids);
            }
        }

        /// <summary>Adds the ids inside the property at <paramref name="path"/> to <paramref name="ids"/>.</summary>
        private static void AddIds(SerializedObject owner, string path, Dictionary<long, string> ids)
        {
            SerializedProperty root = owner.FindProperty(path);
            if (root == null)
            {
                return;
            }

            SerializedProperty iterator = root.Copy();
            SerializedProperty end = root.GetEndProperty(true);
            bool enter = true;
            bool first = true;
            while (first || iterator.Next(enter))
            {
                first = false;
                if (SerializedProperty.EqualContents(iterator, end))
                {
                    break;
                }

                enter = iterator.propertyType != SerializedPropertyType.String;
                AddId(iterator, iterator.propertyPath, ids);
            }
        }

        private static void AddId(SerializedProperty property, string path, Dictionary<long, string> ids)
        {
            if (property.propertyType != SerializedPropertyType.ManagedReference)
            {
                return;
            }

            long id = property.managedReferenceId;
            if (id >= 0 && !ids.ContainsKey(id))
            {
                ids.Add(id, path);
            }
        }

        private static string ElementPath(string listPath, int index)
        {
            return listPath + ".Array.data[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]";
        }

        /// <summary>One copy: what it may leave behind, and the instance each copied reference id became.</summary>
        private sealed class CopyPass
        {
            /// <summary>Nothing may be lost: a value that cannot be copied as it is is a fault.</summary>
            public readonly bool Whole;

            /// <summary>Source and destination are one object: a reference slot gets the source's instance.</summary>
            public readonly bool KeepInstances;

            public readonly Dictionary<long, object> Clones = new Dictionary<long, object>();

            public CopyPass(bool whole, bool keepInstances)
            {
                Whole = whole;
                KeepInstances = keepInstances;
            }
        }
    }
}