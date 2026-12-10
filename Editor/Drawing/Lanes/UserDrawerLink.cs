using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Lanes
{
    /// <summary>
    /// Lanes 3 and 5 (Decisions.md, K11 and K13): a project QuetzDrawer in a node's chain. The instance lives as long as the node. Its draw is bracketed:
    /// pending writes are applied before it runs (ApplyModifiedProperties would overwrite a change the drawer makes in place); a drawer
    /// that changed the live object and set it dirty is read again before the next link draws and after it returns. A drawer that throws
    /// is logged once with its stack trace, ends the event with ExitGUI so Unity resets its layout stacks, and from the next event draws an
    /// error box instead. An exception that only came up through the drawer's CallNextDrawer (a Unity drawer of a child, say) is not the
    /// drawer's: it is logged once against the property and ends the event the same way, and the drawer is faulted only when the rest of
    /// the chain keeps failing on consecutive draws, so a one-off failure below leaves the value editable.
    /// </summary>
    internal sealed class UserDrawerLink : DrawerLink
    {
        /// <summary>Failures of the rest of the chain in a row, with no completed draw outside Layout between them, that fault the link.</summary>
        private const int NestedFailuresToFault = 3;

        private static readonly Dictionary<Type, QuetzDrawer> prototypes = new Dictionary<Type, QuetzDrawer>();

        private readonly QuetzDrawer drawer;
        private readonly string key;
        private string fault;
        private int nestedFailures;

        private UserDrawerLink(QuetzDrawer drawer, string key)
        {
            this.drawer = drawer;
            this.key = key;
        }

        /// <summary>The drawer's type, for diagnostics.</summary>
        public Type DrawerType => drawer.GetType();

        /// <summary>Set once the drawer failed: the link draws this message instead from the next event.</summary>
        public string Fault => fault;

        /// <summary>A link for <paramref name="drawerType"/> when its prototype's CanDrawProperty accepts the node; null otherwise.</summary>
        public static UserDrawerLink TryCreate(QuetzProperty node, Type drawerType)
        {
            string key = "drawer:" + TypeNames.Format(drawerType) + ":" + TypeNames.Format(node.Tree.RootType) + "." + node.Path;
            if (!prototypes.TryGetValue(drawerType, out QuetzDrawer prototype))
            {
                InvokeGuard.TryGet(() => (QuetzDrawer)Activator.CreateInstance(drawerType), "drawer-create:" + TypeNames.Format(drawerType), out prototype);
                prototypes.Add(drawerType, prototype);
            }

            if (prototype == null || !InvokeGuard.TryGet(() => prototype.CanDraw(node), key + ":can-draw", out bool accepted) || !accepted)
            {
                return null;
            }

            if (!InvokeGuard.TryGet(() => (QuetzDrawer)Activator.CreateInstance(drawerType), "drawer-create:" + TypeNames.Format(drawerType), out QuetzDrawer instance) ||
                instance == null)
            {
                return null;
            }

            return new UserDrawerLink(instance, key);
        }

        /// <summary>Binds the drawer to the node and the link after it; a drawer whose Initialize throws starts faulted.</summary>
        public void Setup(QuetzProperty node)
        {
            try
            {
                drawer.Setup(node, Next);
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                fault = FaultText();
                InvokeGuard.LogErrorOnce(key, $"{TypeNames.Format(drawer.GetType())}.Initialize failed for {node.Path}: {InvokeGuard.DescribeWithStack(exception)}");
            }
        }

        public override bool Draw(QuetzProperty node, GUIContent label)
        {
            if (fault != null)
            {
                Rect row = QuetzLayout.FieldRow(QuetzLayout.LineHeight);
                EditorGUI.HelpBox(row, fault, MessageType.Error);
                return true;
            }

            QuetzPropertyTree tree = node.Tree;
            tree.ApplyIfModified();
            tree.ResyncIfFingerprintMoved();
            try
            {
                drawer.Draw(label);
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                if (drawer.TakeNested(exception))
                {
                    NestedFailure(node, exception);
                }
                else
                {
                    fault = FaultText();
                    InvokeGuard.LogErrorOnce(key, $"{TypeNames.Format(drawer.GetType())} failed while drawing {node.Path}: {InvokeGuard.DescribeWithStack(exception)}");
                }

                tree.SkipUntilLayout();
                tree.RequestRepaint();

                // The drawer may have left layout groups open: end the event so Unity resets its GUI stacks.
                GUIUtility.ExitGUI();
            }

            if (Event.current != null && Event.current.type != EventType.Layout)
            {
                nestedFailures = 0;
            }

            tree.ApplyIfModified();
            tree.ResyncIfFingerprintMoved();
            return true;
        }

        /// <summary>
        /// The rest of the chain threw through the drawer's CallNextDrawer: logged once against the property, not blamed on the drawer.
        /// Only a failure that repeats faults the link, which then contains it behind an error box instead of a blank inspector.
        /// </summary>
        private void NestedFailure(QuetzProperty node, Exception exception)
        {
            string drawerName = TypeNames.Format(drawer.GetType());
            string where = TypeNames.Format(node.Tree.RootType) + "." + node.Path;
            InvokeGuard.LogErrorOnce(key + ":below",
                $"Drawing {where} failed in its drawer chain below {drawerName}, not in that drawer: {InvokeGuard.DescribeWithStack(exception)}");
            nestedFailures++;
            if (nestedFailures < NestedFailuresToFault)
            {
                return;
            }

            fault = $"Drawing {node.Path} keeps failing; see the console.";
            InvokeGuard.LogErrorOnce(key + ":below-fault",
                $"Drawing {where} keeps failing below {drawerName}; an error box replaces it until the inspector is built again.");
        }

        private string FaultText()
        {
            return TypeNames.Format(drawer.GetType()) + " failed; see the console.";
        }
    }
}