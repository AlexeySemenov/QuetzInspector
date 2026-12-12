using System;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Utilities;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// The structural changes of a list. Add is '+' (a CustomAddFunction runs instead when the list has one); Remove, Clear and their custom forms
    /// run a CustomRemoveElementFunction when the list has one; Drop inserts objects at <see cref="ListOp.Index"/> (appends at -1); AddManaged appends
    /// an instance of <see cref="ListOp.Managed"/> (null for None); Paste appends a copy of the element Quetz's clipboard holds (ListClipboard).
    /// </summary>
    internal enum ListOpKind
    {
        Add,
        Insert,
        Remove,
        Move,
        Clear,
        SetSize,
        Drop,
        AddManaged,
        CustomAdd,
        CustomRemove,
        Paste
    }

    /// <summary>One structural change of a list: what, at which index, to where or what size, the objects dropped, the managed type added.</summary>
    internal readonly struct ListOp
    {
        public readonly ListOpKind Kind;
        public readonly int Index;
        public readonly int To;
        public readonly int Size;
        public readonly Object[] Objects;
        public readonly Type Managed;

        public ListOp(ListOpKind kind, int index = -1, int to = -1, int size = -1, Object[] objects = null, Type managed = null)
        {
            Kind = kind;
            Index = index;
            To = to;
            Size = size;
            Objects = objects;
            Managed = managed;
        }
    }

    /// <summary>
    /// Requests a structural change of a list (Decisions.md, K27): queued on the root draw (DrawContext.Schedule), run after every tree applied,
    /// in the same event and one undo group, marked structural (a move as a child change, K9), the children rebuilt on the next Layout; outside
    /// a draw it runs at once. ListWriter performs it.
    /// </summary>
    internal static class ListOperations
    {
        public static void Request(QuetzProperty list, ListOp op)
        {
            if (list?.List == null || list.Tree.IsDisposed)
            {
                return;
            }

            QuetzPropertyTree tree = list.Tree;
            string key = "list-op:" + TypeNames.Format(tree.RootType) + "." + list.Path + ":" + op.Kind;
            DrawContext.Schedule(new PendingAction(tree, tree.Targets, ListWriter.UndoName(op.Kind), () => ListWriter.Run(list, op), key));
        }
    }
}