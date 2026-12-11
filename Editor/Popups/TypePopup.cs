using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Values.ManagedReferences;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Popups
{
    /// <summary>
    /// The type picker's popup (Decisions.md, Q13, Q37): the selector list below the activator, as wide as it, with a focused search field even
    /// for one item, None on top and the candidate types flat and alphabetical below it, the current type highlighted. A pick is reported once,
    /// after the popup's own event; Escape or closing without a pick reports nothing. Written fresh on SelectorPopup (no third-party code).
    /// </summary>
    internal static class TypePopup
    {
        private const string None = "None";

        private static readonly SkinIcon classIcon = new SkinIcon("cs Script Icon");

        /// <summary>Opens the popup for <paramref name="candidates"/>; ends the GUI event.</summary>
        public static void Show(Rect activator, IReadOnlyList<Type> candidates, Type current, Action<Type> picked)
        {
            SelectorRow[] rows = new SelectorRow[candidates.Count + 1];
            rows[0] = new SelectorRow(None, None, null, 0, 0);
            int highlighted = current == null ? -1 : 0;
            for (int i = 0; i < candidates.Count; i++)
            {
                string name = ManagedReferenceCandidates.DisplayName(candidates[i]);
                rows[i + 1] = new SelectorRow(name, name, classIcon.Image, 0, i + 1);
                if (candidates[i] == current)
                {
                    highlighted = i + 1;
                }
            }

            SelectorPopup.Show(activator, activator.width, rows, highlighted, true, item =>
            {
                if (item < 0 || item > candidates.Count)
                {
                    return;
                }

                Type type = item == 0 ? null : candidates[item - 1];
                InvokeGuard.TryRunOutsideGui(() => picked(type), "the type picker (" + (type != null ? type.Name : None) + ")");
            });
        }
    }
}