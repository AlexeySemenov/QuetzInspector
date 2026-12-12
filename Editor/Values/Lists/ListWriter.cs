using System;
using System.Collections;
using System.Reflection;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// Performs one list operation on every target (Decisions.md, K27). A Quetz write opens one undo group named after the operation and, per
    /// target, a SerializedObject of that target alone (each target's own list, Q34): the operation, then ApplyModifiedProperties (OnValidate runs
    /// there); the group is collapsed into one undo step. '+' adds a fresh default (Q13, ElementDefaults) or, with AddCopiesLastElement, keeps
    /// Unity's copy of the last element; a returning CustomAddFunction runs once per target on that target's own owner and its element is written
    /// (D9); a remove deletes until the size dropped (an older Unity first nulls an object element; Spikes.md SP2). A list whose structure
    /// belongs to the project (K28: a void CustomAddFunction or a CustomRemoveElementFunction) runs the project's function per target on that
    /// target's owner instead, with no undo of Quetz's own, then sets the targets dirty; Clear Collection removes its elements one by one, last
    /// first; Set Collection Size, drops and Paste Element are refused. Paste Element appends a copy of the clipboard's element to target 0's list
    /// only, as Odin's does (K35). Afterwards the list's children are rebuilt on the next Layout, the tree reads its
    /// targets again, and the change is marked: structural, except a move, which is a change of the list's children (K9).
    /// </summary>
    internal static class ListWriter
    {
        public static void Run(QuetzProperty list, ListOp op)
        {
            QuetzPropertyTree tree = list.Tree;
            if (tree.IsDisposed || !tree.TargetsAlive() || list.SerializedProperty == null || list.List == null)
            {
                return;
            }

            ListSettings settings = list.List.Settings;
            Type ownerType = ListFunctions.OwnerType(list);
            string context = TypeNames.Format(tree.RootType) + "." + list.Path;
            switch (op.Kind)
            {
                case ListOpKind.Add:
                case ListOpKind.CustomAdd:
                    MethodInfo add = ListFunctions.AddFunction(ownerType, settings.CustomAddFunction);
                    if (add != null)
                    {
                        if (add.ReturnType == typeof(void))
                        {
                            RunProjectOwned(list, op, add, null, context);
                        }
                        else
                        {
                            RunWrites(list, new ListOp(ListOpKind.CustomAdd), add, context);
                        }

                        return;
                    }

                    if (op.Kind == ListOpKind.CustomAdd)
                    {
                        return;
                    }

                    break;
                case ListOpKind.Remove:
                case ListOpKind.CustomRemove:
                case ListOpKind.Clear:
                    MethodInfo remove = ListFunctions.RemoveFunction(ownerType, settings.CustomRemoveElementFunction);
                    if (remove != null)
                    {
                        RunProjectOwned(list, op, null, remove, context);
                        return;
                    }

                    if (op.Kind == ListOpKind.CustomRemove)
                    {
                        return;
                    }

                    break;
                case ListOpKind.SetSize:
                case ListOpKind.Drop:
                case ListOpKind.Paste:
                    if (MenuItems.IsProjectOwned(list) || op.Kind == ListOpKind.Paste && !ListClipboard.CanPaste(list))
                    {
                        // K28: the project owns this list's structure; Unity-side growth would leave entries its functions never made.
                        return;
                    }

                    break;
            }

            RunWrites(list, op, null, context);
        }

        /// <summary>The undo group name of an operation.</summary>
        public static string UndoName(ListOpKind kind)
        {
            switch (kind)
            {
                case ListOpKind.Insert:
                    return "Insert Element";
                case ListOpKind.Remove:
                case ListOpKind.CustomRemove:
                    return "Remove Element";
                case ListOpKind.Move:
                    return "Move Element";
                case ListOpKind.Clear:
                    return MenuItems.ClearCollection;
                case ListOpKind.SetSize:
                    return MenuItems.SetCollectionSize;
                case ListOpKind.Drop:
                    return "Drop Objects";
                case ListOpKind.Paste:
                    return MenuItems.PasteElement;
                default:
                    return "Add Element";
            }
        }

        private static void RunWrites(QuetzProperty list, ListOp op, MethodInfo returningAdd, string context)
        {
            QuetzPropertyTree tree = list.Tree;
            Object[] targets = tree.Targets;
            string path = list.SerializedProperty.propertyPath;
            bool wrote = false;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                // K35: Paste Element appends to target 0's list only, as Odin's does.
                int count = op.Kind == ListOpKind.Paste ? Math.Min(1, targets.Length) : targets.Length;
                for (int i = 0; i < count; i++)
                {
                    // D9: a returning add runs once per target, on that target's own owner, so each target receives its own element.
                    object made = null;
                    if (returningAdd != null && !TryCall(list, i, returningAdd, null, context, out made))
                    {
                        continue;
                    }

                    using (SerializedObject single = new SerializedObject(targets[i]))
                    {
                        SerializedProperty property = single.FindProperty(path);
                        if (property == null || !property.isArray || property.propertyType == SerializedPropertyType.String)
                        {
                            continue;
                        }

                        if (Apply(list, op, property, made, returningAdd != null, context))
                        {
                            single.ApplyModifiedProperties();
                            wrote = true;
                        }
                    }
                }
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
                Undo.SetCurrentGroupName(UndoName(op.Kind));
                if (wrote)
                {
                    MoveMissingSlots(list, path, op);
                }

                Finish(list, op.Kind != ListOpKind.Move, wrote);
            }
        }

        /// <summary>
        /// The D18 boxes in the list's elements follow the operation until the next save (MissingTypes): Unity keeps a missing type's data only
        /// in an element that keeps its index, so the boxes of a removed element and of every element the operation moves go. An append, a growth
        /// and a drop move no element.
        /// </summary>
        private static void MoveMissingSlots(QuetzProperty list, string path, ListOp op)
        {
            MissingTypes missing = list.Tree.MissingTypes;
            switch (op.Kind)
            {
                case ListOpKind.Insert:
                    missing.InsertElement(path, Math.Max(0, op.Index));
                    break;
                case ListOpKind.Remove:
                case ListOpKind.CustomRemove:
                    missing.RemoveElement(path, op.Index);
                    break;
                case ListOpKind.Move:
                    missing.MoveElement(path, op.Index, op.To);
                    break;
                case ListOpKind.Clear:
                    missing.Truncate(path, 0);
                    break;
                case ListOpKind.SetSize:
                    missing.Truncate(path, Math.Max(0, op.Size));
                    break;
            }
        }

        /// <summary>One target's list, through its own SerializedObject; true when it changed.</summary>
        private static bool Apply(QuetzProperty list, ListOp op, SerializedProperty property, object made, bool hasMade, string context)
        {
            int size = property.arraySize;
            Type elementType = list.List.ElementType;
            switch (op.Kind)
            {
                case ListOpKind.Add:
                case ListOpKind.CustomAdd:
                    property.InsertArrayElementAtIndex(size);
                    SerializedProperty added = property.GetArrayElementAtIndex(size);
                    if (hasMade)
                    {
                        ElementDefaults.WriteValue(added, made);
                        ManagedReferenceCloner.DetachReferences(added);
                    }
                    else if (list.List.Settings.AddCopiesLastElement && size > 0)
                    {
                        CopyLast(property, added, size, context);
                    }
                    else
                    {
                        ElementDefaults.Write(added, elementType, context);
                    }

                    return true;
                case ListOpKind.AddManaged:
                    property.InsertArrayElementAtIndex(size);
                    SerializedProperty slot = property.GetArrayElementAtIndex(size);
                    if (slot.propertyType == SerializedPropertyType.ManagedReference)
                    {
                        slot.managedReferenceValue = CreateManaged(op.Managed, context);
                    }
                    else
                    {
                        ElementDefaults.Write(slot, elementType, context);
                    }

                    return true;
                case ListOpKind.Insert:
                    int at = Mathf.Clamp(op.Index, 0, size);
                    property.InsertArrayElementAtIndex(at);
                    ElementDefaults.Write(property.GetArrayElementAtIndex(at), elementType, context);
                    return true;
                case ListOpKind.Remove:
                    if (op.Index < 0 || op.Index >= size)
                    {
                        return false;
                    }

                    Delete(property, op.Index);
                    return true;
                case ListOpKind.Move:
                    if (op.Index < 0 || op.Index >= size || op.To < 0 || op.To >= size || op.Index == op.To)
                    {
                        return false;
                    }

                    return property.MoveArrayElement(op.Index, op.To);
                case ListOpKind.Clear:
                    if (size == 0)
                    {
                        return false;
                    }

                    property.ClearArray();
                    return true;
                case ListOpKind.SetSize:
                    int count = Math.Max(0, op.Size);
                    if (count == size)
                    {
                        return false;
                    }

                    property.arraySize = count;
                    for (int i = size; i < count; i++)
                    {
                        // Growth copies the last element into every new slot: each gets a fresh default instead (SR slots null).
                        ElementDefaults.Write(property.GetArrayElementAtIndex(i), elementType, context);
                    }

                    return true;
                case ListOpKind.Drop:
                    return Drop(property, op, elementType, AllowsSceneObjects(list));
                case ListOpKind.Paste:
                    property.InsertArrayElementAtIndex(size);
                    return ListClipboard.Write(property.GetArrayElementAtIndex(size), context);
                default:
                    return false;
            }
        }

        /// <summary>
        /// AddCopiesLastElement (Q14): Unity copies the last element into the new slot, except a managed-reference element, which it leaves null
        /// (Spikes.md, SP4): that one is cloned. A managed reference inside the copy must not share its id with the source (K29).
        /// </summary>
        private static void CopyLast(SerializedProperty property, SerializedProperty added, int size, string context)
        {
            if (added.propertyType != SerializedPropertyType.ManagedReference)
            {
                ManagedReferenceCloner.DetachReferences(added);
                return;
            }

            if (!ManagedReferenceCloner.TryClone(property.GetArrayElementAtIndex(size - 1), added, out string fault))
            {
                InvokeGuard.LogOnce("list-copy:" + context, $"{context}: the last element was not copied ({fault}); a null element was added.");
            }
        }

        /// <summary>Deletes element <paramref name="index"/>, twice when the first call only nulled an object element (Spikes.md, SP2).</summary>
        private static void Delete(SerializedProperty property, int index)
        {
            int before = property.arraySize;
            property.DeleteArrayElementAtIndex(index);
            if (property.arraySize == before)
            {
                property.DeleteArrayElementAtIndex(index);
            }
        }

        /// <summary>
        /// Inserts the dropped objects the element type accepts at the op's index (appended when it is -1); a GameObject gives its component; scene
        /// objects only when <paramref name="sceneObjects"/>.
        /// </summary>
        private static bool Drop(SerializedProperty property, ListOp op, Type elementType, bool sceneObjects)
        {
            if (op.Objects == null || elementType != null && !typeof(Object).IsAssignableFrom(elementType))
            {
                return false;
            }

            int size = property.arraySize;
            int at = op.Index < 0 || op.Index > size ? size : op.Index;
            bool wrote = false;
            foreach (Object dropped in op.Objects)
            {
                Object accepted = Accept(dropped, elementType, sceneObjects);
                if (accepted == null)
                {
                    continue;
                }

                property.InsertArrayElementAtIndex(at);
                property.GetArrayElementAtIndex(at).objectReferenceValue = accepted;
                at++;
                wrote = true;
            }

            return wrote;
        }

        /// <summary>
        /// The object a slot of <paramref name="elementType"/> takes for <paramref name="dropped"/>; null when it takes none. A scene object (one
        /// that is not an asset) only when <paramref name="sceneObjects"/> (<see cref="AllowsSceneObjects"/>), as the element's own object field.
        /// </summary>
        public static Object Accept(Object dropped, Type elementType, bool sceneObjects)
        {
            if (dropped == null)
            {
                return null;
            }

            Object fit = null;
            if (elementType == null || elementType.IsInstanceOfType(dropped))
            {
                fit = dropped;
            }
            else if (dropped is GameObject gameObject && typeof(Component).IsAssignableFrom(elementType))
            {
                fit = gameObject.GetComponent(elementType);
            }

            if (fit == null || !sceneObjects && !EditorUtility.IsPersistent(fit))
            {
                return null;
            }

            return fit;
        }

        /// <summary>
        /// Whether a drop on <paramref name="list"/>, or a paste into it, may hold scene objects, as an element's own object field: Unity's rule
        /// (only a target that is not an asset takes them, judged on target 0), and not when the element entry carries AssetsOnly (the list's own,
        /// K19, or the element type's).
        /// </summary>
        public static bool AllowsSceneObjects(QuetzProperty list)
        {
            Object[] targets = list.Tree.Targets;
            if (targets.Length == 0 || targets[0] == null || EditorUtility.IsPersistent(targets[0]))
            {
                return false;
            }

            return list.Member == null || !ElementEntries.For(list.Member, list.ValueType).HasAttribute<AssetsOnlyAttribute>();
        }

        /// <summary>
        /// K28: the project's function runs per target on that target's owner, inside the project-callback scope (so the size it changes is not an
        /// outside change, K26), with no undo of Quetz's own; the targets are set dirty afterwards. A static add runs once.
        /// </summary>
        private static void RunProjectOwned(QuetzProperty list, ListOp op, MethodInfo add, MethodInfo remove, string context)
        {
            QuetzPropertyTree tree = list.Tree;
            Object[] targets = tree.Targets;
            bool ran = false;
            // The project's own undo records, if it makes any, stay apart from the step before.
            Undo.IncrementCurrentGroup();
            try
            {
                using (ProjectCallbackScope.Enter(tree))
                {
                    for (int i = 0; i < targets.Length; i++)
                    {
                        if (add != null)
                        {
                            if (!add.IsStatic || i == 0)
                            {
                                ran |= TryCall(list, i, add, null, context, out _);
                            }
                        }
                        else if (op.Kind == ListOpKind.Clear)
                        {
                            object[] elements = Elements(list, i);
                            for (int k = elements.Length - 1; k >= 0; k--)
                            {
                                ran |= TryRemove(list, i, remove, elements[k], context);
                            }
                        }
                        else if (TryGetElement(list, i, op.Index, out object element))
                        {
                            ran |= TryRemove(list, i, remove, element, context);
                        }

                        if (targets[i] != null)
                        {
                            EditorUtility.SetDirty(targets[i]);
                            PrefabUtility.RecordPrefabInstancePropertyModifications(targets[i]);
                        }
                    }

                    // Before the scope reads the targets again: the elements a removal took away have properties Unity no longer serves.
                    list.InvalidateChildren();
                }
            }
            finally
            {
                if (ran && list.SerializedProperty != null)
                {
                    MoveMissingSlots(list, list.SerializedProperty.propertyPath, op);
                }

                Finish(list, true, ran);
            }
        }

        private static bool TryRemove(QuetzProperty list, int target, MethodInfo remove, object element, string context)
        {
            Type parameter = remove.GetParameters()[0].ParameterType;
            if (element != null ? !parameter.IsInstanceOfType(element) : parameter.IsValueType)
            {
                InvokeGuard.LogOnce("list-remove-shape:" + context, $"{context}: the CustomRemoveElementFunction \"{remove.Name}\" does not take {TypeNames.Format(element?.GetType())}.");
                return false;
            }

            return TryCall(list, target, remove, new[] { element }, context, out _);
        }

        /// <summary>Calls <paramref name="method"/> on target <paramref name="target"/>'s owner of the list (a click: a failure is logged every time).</summary>
        private static bool TryCall(QuetzProperty list, int target, MethodInfo method, object[] arguments, string context, out object result)
        {
            object returned = null;
            bool called = false;
            bool succeeded = InvokeGuard.TryRunReported(() =>
            {
                called = PropertyPathWalker.TryInvokeOnParent(list, target, owner => returned = method.Invoke(method.IsStatic ? null : owner, arguments));
            }, context + " (" + method.Name + ")");
            result = returned;
            return succeeded && called;
        }

        /// <summary>The list's elements on one target, copied, so a function that replaces the list leaves the iteration intact.</summary>
        private static object[] Elements(QuetzProperty list, int target)
        {
            if (!PropertyPathWalker.TryGetValue(list, target, out object value) || !(value is IList items))
            {
                return Array.Empty<object>();
            }

            object[] copy = new object[items.Count];
            items.CopyTo(copy, 0);
            return copy;
        }

        private static bool TryGetElement(QuetzProperty list, int target, int index, out object element)
        {
            element = null;
            if (!PropertyPathWalker.TryGetValue(list, target, out object value) || !(value is IList items) || index < 0 || index >= items.Count)
            {
                return false;
            }

            element = items[index];
            return true;
        }

        /// <summary>A new instance of a picked managed-reference type, per target; null for None or when its constructor throws.</summary>
        private static object CreateManaged(Type type, string context)
        {
            if (type == null)
            {
                return null;
            }

            object created = null;
            InvokeGuard.TryRunReported(() => created = Activator.CreateInstance(type, true), context + ": the constructor of " + type.Name);
            return created;
        }

        private static void Finish(QuetzProperty list, bool structural, bool changed)
        {
            list.InvalidateChildren();
            list.Tree.ResyncAfterExternalWrite();
            if (!changed)
            {
                return;
            }

            if (structural)
            {
                ValueChangeTracker.MarkStructural(list);
            }
            else
            {
                ValueChangeTracker.MarkChildChanged(list);
            }
        }
    }
}