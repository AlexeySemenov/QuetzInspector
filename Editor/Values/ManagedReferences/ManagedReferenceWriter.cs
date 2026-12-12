using System;
using System.Reflection;
using System.Runtime.Serialization;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.ManagedReferences
{
    /// <summary>
    /// Change Type (Decisions.md, Q37, K29): one new instance of the picked type per target, made by its parameterless constructor of any access
    /// inside InvokeGuard, written through each target's own SerializedObject (managedReferenceValue: a new reference id per target, never one
    /// shared between them), all in one collapsed undo step named "Change Type". Afterwards the node's children are rebuilt on the next Layout,
    /// the tree reads its targets again, and the change is the node's own: its handlers and every ancestor's IncludeChildren handlers run, once
    /// per target. None writes null; on a slot whose type no longer loads it writes nothing, as Unity reads that slot as null already, so the
    /// slot keeps its data and its D18 box (Unity's own clear of such a slot is not undoable). A picked type replaces the slot's data, and the
    /// tree forgets its missing type (MissingTypes).
    /// </summary>
    internal static class ManagedReferenceWriter
    {
        public const string UndoName = "Change Type";

        public static void SetType(QuetzProperty node, Type typeOrNull)
        {
            if (node?.SerializedProperty == null || node.Tree.IsDisposed || !node.Tree.TargetsAlive())
            {
                return;
            }

            QuetzPropertyTree tree = node.Tree;
            string context = TypeNames.Format(tree.RootType) + "." + node.Path;
            string path = node.SerializedProperty.propertyPath;
            Object[] targets = tree.Targets;
            bool wrote = false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                for (int i = 0; i < targets.Length; i++)
                {
                    object instance = null;
                    if (typeOrNull != null && !TryCreate(typeOrNull, context, out instance))
                    {
                        continue;
                    }

                    using (SerializedObject single = new SerializedObject(targets[i]))
                    {
                        SerializedProperty property = single.FindProperty(path);
                        if (property == null || property.propertyType != SerializedPropertyType.ManagedReference)
                        {
                            continue;
                        }

                        if (!TryWrite(property, instance, context))
                        {
                            continue;
                        }

                        single.ApplyModifiedProperties();
                        wrote = true;
                    }
                }
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
                Undo.SetCurrentGroupName(UndoName);
                node.InvalidateChildren();
                if (wrote && typeOrNull != null)
                {
                    tree.MissingTypes.ForgetSlot(path);
                }

                tree.ResyncAfterExternalWrite();
                if (wrote)
                {
                    ValueChangeTracker.MarkStructural(node);
                }

                tree.RequestRepaint();
            }
        }

        /// <summary>A new instance of <paramref name="type"/>: its parameterless constructor of any access, else uninitialized; false when neither works.</summary>
        public static bool TryCreate(Type type, string context, out object instance)
        {
            object made = null;
            ConstructorInfo constructor = type.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (constructor != null || type.IsValueType)
            {
                InvokeGuard.TryRunReported(() => made = Activator.CreateInstance(type, true), context + ": the constructor of " + type.Name);
            }
            else
            {
                try
                {
                    made = FormatterServices.GetUninitializedObject(type);
                }
                catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
                {
                    InvokeGuard.LogErrorOnce("managed-create:" + context + ":" + type.FullName, context + ": no instance of " + type.Name + " (" + InvokeGuard.Describe(exception) + ").");
                }
            }

            instance = made;
            return made != null;
        }

        /// <summary>managedReferenceValue on Unity's side: a type Unity refuses (a struct, a type it cannot serialize) is logged, nothing written.</summary>
        private static bool TryWrite(SerializedProperty property, object instance, string context)
        {
            try
            {
                property.managedReferenceValue = instance;
                return true;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                UnityEngine.Debug.LogError("[Quetz] " + context + ": " + UndoName + " to " + (instance != null ? instance.GetType().Name : "None") + " failed (" + InvokeGuard.Describe(exception) + ").");
                return false;
            }
        }
    }
}