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
    /// for one item, None on top and the candidate types flat and alphabetical below it, the current value highlighted: None for a null
    /// reference, the type's row for a candidate type, no row for a type that is not a candidate or when nothing is current (a list's '+'). A
    /// pick is reported once, after the popup's own event; Escape or closing without a pick reports nothing. Written fresh on SelectorPopup (no
    /// third-party code).
    /// </summary>
    internal static class TypePopup
    {
        private const string None = "None";

        private static readonly SkinIcon classIcon = new SkinIcon("cs Script Icon");

        /// <summary>
        /// Opens the popup for <paramref name="candidates"/>; ends the GUI event. <paramref name="current"/> is the value's type, null for none;
        /// <paramref name="noneIsCurrent"/>: the reference holds null, so None is the current value.
        /// </summary>
        public static void Show(Rect activator, IReadOnlyList<Type> candidates, Type current, bool noneIsCurrent, Action<Type> picked)
        {
            SelectorRow[] rows = new SelectorRow[candidates.Count + 1];
            rows[0] = new SelectorRow(None, None, null, 0, 0);
            int highlighted = current == null && noneIsCurrent ? 0 : -1;
            for (int i = 0; i < candidates.Count; i++)
            {
                string name = ManagedReferenceCandidates.DisplayName(candidates[i]);
                rows[i + 1] = new SelectorRow(name, name, classIcon.Image, 0, i + 1);
                if (current != null && candidates[i] == current)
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