using System;
using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// Quetz's element clipboard (Decisions.md, K35). A list row's Copy (Unity's item in the row's property menu, PropertyMenuHook) copies the
    /// element of target 0 here at once and deep: a Unity object as it is; a value type, a string or a generic class through boxedValue, with the
    /// managed references inside it, which boxedValue answers as live instances, cloned into a hidden holder; a managed reference, or a class
    /// element holding managed references, cloned into the holder whole, with a new instance for each reference (ManagedReferenceCloner). The copy
    /// holds while the system copy buffer still holds what was in it right after that Copy; once something else was copied, the buffer's text
    /// counts as a string, as Odin's clipboard does. Paste Element appends a copy of it to a list whose element type it fits, with new reference
    /// ids every time; a Unity object never goes into a [SerializeReference] list, a scene object only into a list that a drop could put it in
    /// (ListWriter.AllowsSceneObjects), a value never into a list of Unity objects.
    /// </summary>
    internal static class ListClipboard
    {
        private const string HolderSlot = "value";
        private const string HolderReferences = "held";

        private static Form form;
        private static object boxed;
        private static Object unityObject;
        private static Type valueType;
        private static string buffer;
        private static bool nullReference;
        private static string[] referencePaths = Array.Empty<string>();
        private static ListClipboardHolder holder;

        private enum Form
        {
            None,
            UnityObject,
            Boxed,
            Managed
        }

        /// <summary>
        /// Copies element <paramref name="elementPath"/> of <paramref name="target"/>, declared as <paramref name="declaredType"/>; called after
        /// Unity's own Copy wrote the system copy buffer. A failure leaves the clipboard empty and is logged once.
        /// </summary>
        public static void Copy(Object target, string elementPath, Type declaredType)
        {
            Clear();
            if (target == null || declaredType == null)
            {
                return;
            }

            try
            {
                bool taken;
                using (SerializedObject source = new SerializedObject(target))
                {
                    SerializedProperty element = source.FindProperty(elementPath);
                    taken = element != null && Take(element, declaredType, TypeNames.Format(target.GetType()) + "." + elementPath);
                }

                if (!taken)
                {
                    Clear();
                    return;
                }

                buffer = EditorGUIUtility.systemCopyBuffer ?? string.Empty;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                Clear();
                InvokeGuard.LogOnce("list-copy", "an element was not copied for Paste Element (" + InvokeGuard.Describe(exception) + ").");
            }
        }

        /// <summary>
        /// Whether Paste Element can append the clipboard's element to <paramref name="list"/>: the element fits the list's element type and the
        /// kind of its slots; with nothing copied, the system copy buffer's text fits a list of strings.
        /// </summary>
        public static bool CanPaste(QuetzProperty list)
        {
            Type elementType = list?.List?.ElementType;
            if (elementType == null || list.SerializedProperty == null)
            {
                return false;
            }

            Refresh();
            bool referenceSlots = list.Member != null && list.Member.HasAttribute<SerializeReference>();
            switch (form)
            {
                case Form.UnityObject:
                    // A scene object only where a drop takes one: an asset cannot serialize it, and AssetsOnly refuses it.
                    return !referenceSlots && typeof(Object).IsAssignableFrom(elementType) && elementType.IsAssignableFrom(valueType) &&
                        (unityObject == null || EditorUtility.IsPersistent(unityObject) || ListWriter.AllowsSceneObjects(list));
                case Form.Boxed:
                    return !referenceSlots && elementType.IsAssignableFrom(valueType);
                case Form.Managed:
                    return elementType.IsAssignableFrom(valueType) && (referenceSlots || !nullReference);
                default:
                    return !referenceSlots && elementType == typeof(string) && !string.IsNullOrEmpty(EditorGUIUtility.systemCopyBuffer);
            }
        }

        /// <summary>
        /// Writes a copy of the clipboard's element into <paramref name="slot"/>, an element Unity has just inserted as a copy of its neighbour (not
        /// applied); false, with nothing to apply, when it does not fit the slot.
        /// </summary>
        public static bool Write(SerializedProperty slot, string context)
        {
            Refresh();
            switch (form)
            {
                case Form.UnityObject:
                    if (slot.propertyType != SerializedPropertyType.ObjectReference)
                    {
                        return false;
                    }

                    slot.objectReferenceValue = unityObject;
                    return true;
                case Form.Boxed:
                    if (slot.propertyType == SerializedPropertyType.ManagedReference || slot.propertyType == SerializedPropertyType.ObjectReference)
                    {
                        return false;
                    }

                    ElementDefaults.WriteValue(slot, boxed);
                    if (referencePaths.Length > 0 && !WriteReferences(slot, context))
                    {
                        return false;
                    }

                    ManagedReferenceCloner.DetachReferences(slot);
                    return true;
                case Form.Managed:
                    return WriteManaged(slot, context);
                default:
                    if (slot.propertyType != SerializedPropertyType.String)
                    {
                        return false;
                    }

                    slot.stringValue = EditorGUIUtility.systemCopyBuffer ?? string.Empty;
                    return true;
            }
        }

        private static bool Take(SerializedProperty element, Type declaredType, string context)
        {
            switch (element.propertyType)
            {
                case SerializedPropertyType.ObjectReference:
                    unityObject = element.objectReferenceValue;
                    valueType = unityObject != null ? unityObject.GetType() : declaredType;
                    form = Form.UnityObject;
                    return true;
                case SerializedPropertyType.ManagedReference:
                    // The getter answers the live instance (Spikes.md, SP3): read for its type only; the holder gets a clone.
                    object live = element.managedReferenceValue;
                    valueType = live != null ? live.GetType() : declaredType;
                    form = Form.Managed;
                    nullReference = live == null;
                    return nullReference || Hold(element, null, context);
            }

            if (element.propertyType == SerializedPropertyType.Generic && !declaredType.IsValueType && !declaredType.IsGenericType && HoldsReferences(element))
            {
                // A class element is serialized by value, as its declared type: the holder's slot gets an instance of it, then its members.
                valueType = declaredType;
                form = Form.Managed;
                return Hold(element, declaredType, context);
            }

            boxed = element.boxedValue;
            valueType = declaredType;
            form = Form.Boxed;
            return HoldReferences(element, context);
        }

        /// <summary>Clones <paramref name="element"/> into the holder's slot, seeded with a fresh <paramref name="seed"/> for a class element.</summary>
        private static bool Hold(SerializedProperty element, Type seed, string context)
        {
            using (SerializedObject owner = new SerializedObject(Holder()))
            {
                SerializedProperty slot = owner.FindProperty(HolderSlot);
                if (seed != null)
                {
                    slot.managedReferenceValue = ElementDefaults.Create(seed, context);
                }

                if (!ManagedReferenceCloner.TryClone(element, slot, out string fault))
                {
                    InvokeGuard.LogOnce("list-copy:" + context, $"{context}: the element was not copied for Paste Element ({fault}).");
                    return false;
                }

                owner.ApplyModifiedPropertiesWithoutUndo();
            }

            return true;
        }

        /// <summary>
        /// Clones the outermost managed references inside a value taken through boxedValue into the holder, with one clone map, so the copy keeps
        /// what they hold now and which of them are one instance; true with nothing to do when there are none.
        /// </summary>
        private static bool HoldReferences(SerializedProperty element, string context)
        {
            List<string> sources = new List<string>();
            if (element.propertyType == SerializedPropertyType.Generic)
            {
                CollectReferences(element, sources);
            }

            if (sources.Count == 0)
            {
                return true;
            }

            using (SerializedObject owner = new SerializedObject(Holder()))
            {
                SerializedProperty references = owner.FindProperty(HolderReferences);
                references.arraySize = 0;
                references.arraySize = sources.Count;
                if (!ManagedReferenceCloner.TryCloneAll(element.serializedObject, sources, owner, HolderPaths(sources.Count), out string fault))
                {
                    InvokeGuard.LogOnce("list-copy:" + context, $"{context}: the element was not copied for Paste Element ({fault}).");
                    return false;
                }

                owner.ApplyModifiedPropertiesWithoutUndo();
            }

            referencePaths = new string[sources.Count];
            for (int i = 0; i < referencePaths.Length; i++)
            {
                referencePaths[i] = sources[i].Substring(element.propertyPath.Length);
            }

            return true;
        }

        /// <summary>
        /// The references held beside a boxed value into <paramref name="slot"/>, which has just taken that value: new instances, over the live
        /// ones the value brought.
        /// </summary>
        private static bool WriteReferences(SerializedProperty slot, string context)
        {
            string fault = "nothing held";
            if (holder != null)
            {
                string[] destinations = new string[referencePaths.Length];
                for (int i = 0; i < destinations.Length; i++)
                {
                    destinations[i] = slot.propertyPath + referencePaths[i];
                }

                using (SerializedObject owner = new SerializedObject(holder))
                {
                    if (ManagedReferenceCloner.TryCloneAll(owner, HolderPaths(destinations.Length), slot.serializedObject, destinations, out fault))
                    {
                        return true;
                    }
                }
            }

            InvokeGuard.LogOnce("list-paste:" + context, $"{context}: the copied element was not pasted ({fault}).");
            return false;
        }

        private static string[] HolderPaths(int count)
        {
            string[] paths = new string[count];
            for (int i = 0; i < count; i++)
            {
                paths[i] = HolderReferences + ".Array.data[" + i.ToString(CultureInfo.InvariantCulture) + "]";
            }

            return paths;
        }

        /// <summary>
        /// The held class value into <paramref name="slot"/>: a managed reference slot gets a clone of it; a class element gets each of its members
        /// cloned over Unity's copy of the neighbour, so no reference id is shared with the neighbour or with an earlier paste.
        /// </summary>
        private static bool WriteManaged(SerializedProperty slot, string context)
        {
            if (nullReference)
            {
                if (slot.propertyType != SerializedPropertyType.ManagedReference)
                {
                    return false;
                }

                slot.managedReferenceValue = null;
                return true;
            }

            if (holder == null || slot.propertyType != SerializedPropertyType.ManagedReference && slot.propertyType != SerializedPropertyType.Generic)
            {
                return false;
            }

            using (SerializedObject owner = new SerializedObject(holder))
            {
                SerializedProperty source = owner.FindProperty(HolderSlot);
                if (source == null || source.managedReferenceId < 0)
                {
                    return false;
                }

                string fault = null;
                bool copied = slot.propertyType == SerializedPropertyType.ManagedReference ? ManagedReferenceCloner.TryClone(source, slot, out fault) : CopyMembers(source, slot, ref fault);
                if (!copied)
                {
                    InvokeGuard.LogOnce("list-paste:" + context, $"{context}: the copied element was not pasted ({fault}).");
                    return false;
                }
            }

            ManagedReferenceCloner.DetachReferences(slot);
            return true;
        }

        private static bool CopyMembers(SerializedProperty source, SerializedProperty slot, ref string fault)
        {
            List<string> names = new List<string>();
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

            SerializedObject owner = source.serializedObject;
            string path = source.propertyPath;
            bool all = true;
            foreach (string name in names)
            {
                SerializedProperty to = slot.FindPropertyRelative(name);
                if (to == null)
                {
                    continue;
                }

                if (!ManagedReferenceCloner.TryClone(owner.FindProperty(path + "." + name), to, out string failed))
                {
                    fault = fault ?? failed;
                    all = false;
                }
            }

            return all;
        }

        /// <summary>Whether the property holds a managed reference below it.</summary>
        private static bool HoldsReferences(SerializedProperty element)
        {
            List<string> paths = new List<string>();
            CollectReferences(element, paths);
            return paths.Count > 0;
        }

        /// <summary>The paths of the managed references below the property, in order; none of those inside another one.</summary>
        private static void CollectReferences(SerializedProperty element, List<string> paths)
        {
            SerializedProperty iterator = element.Copy();
            SerializedProperty end = element.GetEndProperty(true);
            bool enter = true;
            while (iterator.Next(enter))
            {
                if (SerializedProperty.EqualContents(iterator, end))
                {
                    break;
                }

                bool reference = iterator.propertyType == SerializedPropertyType.ManagedReference;
                if (reference)
                {
                    paths.Add(iterator.propertyPath);
                }

                enter = !reference && iterator.propertyType != SerializedPropertyType.String;
            }
        }

        /// <summary>Drops the copy once the system copy buffer holds something else: the user copied again.</summary>
        private static void Refresh()
        {
            if (form != Form.None && !string.Equals(EditorGUIUtility.systemCopyBuffer ?? string.Empty, buffer, StringComparison.Ordinal))
            {
                Clear();
            }
        }

        private static ListClipboardHolder Holder()
        {
            if (holder == null)
            {
                // One holder for the editor session: a domain reload keeps the hidden object and forgets this field.
                ListClipboardHolder[] kept = Resources.FindObjectsOfTypeAll<ListClipboardHolder>();
                holder = kept.Length > 0 ? kept[0] : ScriptableObject.CreateInstance<ListClipboardHolder>();
                holder.hideFlags = HideFlags.HideAndDontSave;
            }

            return holder;
        }

        private static void Clear()
        {
            form = Form.None;
            boxed = null;
            unityObject = null;
            valueType = null;
            buffer = null;
            nullReference = false;
            referencePaths = Array.Empty<string>();
        }
    }
}