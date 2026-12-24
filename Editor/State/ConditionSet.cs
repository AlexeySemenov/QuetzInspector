using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using UnityEngine;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// A member's ShowIf, HideIf, EnableIf, DisableIf, ReadOnly and play-mode attributes. Several conditions combine with AND (Decisions.md, K3
    /// and K40): visible when every ShowIf holds, no HideIf does and the editor's mode does not hide it; own-enabled likewise. A condition is a
    /// member name or an @-expression on the declaring instance, compiled once per parent type (<see cref="ConditionSlot"/>); a condition that
    /// faults (it does not bind, a member on its path is null, or project code throws) leaves the member visible and enabled, logged once, and
    /// its fault stays on the slot for the node's messages.
    /// </summary>
    internal sealed class ConditionSet
    {
        private readonly ConditionKind[] kinds;
        private readonly ConditionSlot[] slots;
        private readonly ModeRules modeRules;

        private ConditionSet(ConditionKind[] kinds, ConditionSlot[] slots, ModeRules modeRules, bool readOnly)
        {
            this.kinds = kinds;
            this.slots = slots;
            this.modeRules = modeRules;
            ReadOnly = readOnly;
        }

        public bool ReadOnly { get; }

        /// <summary>How many conditions the member declares.</summary>
        public int SlotCount => slots.Length;

        /// <summary>Condition <paramref name="index"/> in declaration order; its LastFault is the fault the last Layout left.</summary>
        public ConditionSlot GetSlot(int index)
        {
            return slots[index];
        }

        /// <summary>The member's conditions, or null when it has none. One set per node: each slot keeps its own binding and fault.</summary>
        public static ConditionSet For(MemberEntry member)
        {
            if (member == null)
            {
                return null;
            }

            List<ConditionKind> kinds = null;
            List<ConditionSlot> slots = null;
            ModeRules modeRules = ModeRules.None;
            bool readOnly = false;
            Type owner = member.Member?.DeclaringType;
            foreach (Attribute attribute in member.Attributes)
            {
                switch (attribute)
                {
                    case ShowIfAttribute showIf:
                        Add(ref kinds, ref slots, ConditionKind.Show, owner, member.Name, "ShowIf", showIf.Condition, showIf.Value);
                        break;
                    case HideIfAttribute hideIf:
                        Add(ref kinds, ref slots, ConditionKind.Hide, owner, member.Name, "HideIf", hideIf.Condition, hideIf.Value);
                        break;
                    case EnableIfAttribute enableIf:
                        Add(ref kinds, ref slots, ConditionKind.Enable, owner, member.Name, "EnableIf", enableIf.Condition, enableIf.Value);
                        break;
                    case DisableIfAttribute disableIf:
                        Add(ref kinds, ref slots, ConditionKind.Disable, owner, member.Name, "DisableIf", disableIf.Condition, disableIf.Value);
                        break;
                    case HideInPlayModeAttribute _:
                        modeRules |= ModeRules.HideInPlayMode;
                        break;
                    case HideInEditorModeAttribute _:
                        modeRules |= ModeRules.HideInEditorMode;
                        break;
                    case DisableInPlayModeAttribute _:
                        modeRules |= ModeRules.DisableInPlayMode;
                        break;
                    case DisableInEditorModeAttribute _:
                        modeRules |= ModeRules.DisableInEditorMode;
                        break;
                    case ReadOnlyAttribute _:
                        readOnly = true;
                        break;
                }
            }

            if (slots == null && modeRules == ModeRules.None && !readOnly)
            {
                return null;
            }

            return new ConditionSet(kinds?.ToArray() ?? Array.Empty<ConditionKind>(), slots?.ToArray() ?? Array.Empty<ConditionSlot>(), modeRules, readOnly);
        }

        /// <summary>
        /// Evaluates the editor's mode, then the conditions on the first target's live parent (Q04, Q34). A member the mode hides leaves its
        /// conditions unread: they may name state that exists only in the other mode.
        /// </summary>
        public void Evaluate(QuetzProperty node, out bool visible, out bool ownEnabled)
        {
            bool playing = Application.isPlaying;
            visible = (modeRules & (playing ? ModeRules.HideInPlayMode : ModeRules.HideInEditorMode)) == 0;
            ownEnabled = (modeRules & (playing ? ModeRules.DisableInPlayMode : ModeRules.DisableInEditorMode)) == 0;
            if (!visible || slots.Length == 0)
            {
                return;
            }

            PropertyPathWalker.TryGetParent(node, 0, out object parent);
            for (int i = 0; i < slots.Length; i++)
            {
                if (!slots[i].TryEvaluate(parent, out bool holds, out _))
                {
                    continue;
                }

                switch (kinds[i])
                {
                    case ConditionKind.Show:
                        visible &= holds;
                        break;
                    case ConditionKind.Hide:
                        visible &= !holds;
                        break;
                    case ConditionKind.Enable:
                        ownEnabled &= holds;
                        break;
                    case ConditionKind.Disable:
                        ownEnabled &= !holds;
                        break;
                }
            }
        }

        private static void Add(ref List<ConditionKind> kinds, ref List<ConditionSlot> slots, ConditionKind kind, Type owner, string member, string attribute,
            string condition, object value)
        {
            // An empty condition names nothing: like a fault, it constrains nothing.
            ConditionSlot slot = ConditionSlot.Create(condition, value != null, value, SlotKeys.Make(owner, member, attribute, "Condition", condition));
            if (slot == null)
            {
                return;
            }

            kinds = kinds ?? new List<ConditionKind>();
            slots = slots ?? new List<ConditionSlot>();
            kinds.Add(kind);
            slots.Add(slot);
        }

        private enum ConditionKind
        {
            Show,
            Hide,
            Enable,
            Disable
        }

        [Flags]
        private enum ModeRules
        {
            None = 0,
            HideInPlayMode = 1,
            HideInEditorMode = 2,
            DisableInPlayMode = 4,
            DisableInEditorMode = 8
        }
    }
}