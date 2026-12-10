using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// A member's ShowIf, HideIf, EnableIf, DisableIf and ReadOnly. Several conditions combine with AND (Decisions.md, K3): visible when every ShowIf
    /// holds and no HideIf does; own-enabled when every EnableIf holds and no DisableIf does. Conditions name a member of the declaring
    /// instance; an @ expression waits for Phase 3 and, like a failure, leaves the member visible and enabled with one log line.
    /// </summary>
    internal sealed class ConditionSet
    {
        private static readonly GuardedCondition guarded = new GuardedCondition();

        private readonly List<Condition> conditions;

        // Built once for the node the set belongs to (TreeBuilder makes one set per node): Layout evaluates every condition each time.
        private string[] keys;
        private bool[] reported;

        private ConditionSet(List<Condition> conditions, bool readOnly)
        {
            this.conditions = conditions;
            ReadOnly = readOnly;
        }

        public bool ReadOnly { get; }

        /// <summary>The member's conditions, or null when it has none.</summary>
        public static ConditionSet For(MemberEntry member)
        {
            if (member == null)
            {
                return null;
            }

            List<Condition> conditions = null;
            bool readOnly = false;
            foreach (Attribute attribute in member.Attributes)
            {
                switch (attribute)
                {
                    case ShowIfAttribute showIf:
                        Add(ref conditions, new Condition(ConditionKind.Show, showIf.Condition, showIf.Value));
                        break;
                    case HideIfAttribute hideIf:
                        Add(ref conditions, new Condition(ConditionKind.Hide, hideIf.Condition, hideIf.Value));
                        break;
                    case EnableIfAttribute enableIf:
                        Add(ref conditions, new Condition(ConditionKind.Enable, enableIf.Condition, enableIf.Value));
                        break;
                    case DisableIfAttribute disableIf:
                        Add(ref conditions, new Condition(ConditionKind.Disable, disableIf.Condition, disableIf.Value));
                        break;
                    case ReadOnlyAttribute _:
                        readOnly = true;
                        break;
                }
            }

            return conditions == null && !readOnly ? null : new ConditionSet(conditions ?? new List<Condition>(), readOnly);
        }

        /// <summary>Evaluates on the first target's live parent (Q04, Q34).</summary>
        public void Evaluate(QuetzProperty node, out bool visible, out bool ownEnabled)
        {
            visible = true;
            ownEnabled = true;
            if (conditions.Count == 0)
            {
                return;
            }

            bool hasParent = PropertyPathWalker.TryGetParent(node, 0, out object parent);
            Type parentType = parent?.GetType();
            for (int i = 0; i < conditions.Count; i++)
            {
                Condition condition = conditions[i];
                if (!TryEvaluate(node, i, condition, hasParent, parent, parentType, out bool holds))
                {
                    continue;
                }

                switch (condition.Kind)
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

        private bool TryEvaluate(QuetzProperty node, int index, Condition condition, bool hasParent, object parent, Type parentType, out bool holds)
        {
            holds = false;
            string name = condition.Name;
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }

            if (name[0] == '@')
            {
                Report(node, index, parentType, "the condition \"{0}\" is an expression; Phase 2 shows the member visible and enabled.");
                return false;
            }

            if (!hasParent || parentType == null || !MemberResolver.TryFindValue(parentType, name, out ResolvedMember member))
            {
                Report(node, index, parentType, "the condition member \"{0}\" was not found; the member stays visible and enabled.");
                return false;
            }

            // The member's getter and a compare value's Equals are project code: a failure leaves the member visible and enabled.
            return guarded.TryEvaluate(member, parent, condition, Key(node, index, parentType), out holds);
        }

        /// <summary>The log key of condition <paramref name="index"/>: owner type, member and condition, the same for every node of the member.</summary>
        private string Key(QuetzProperty node, int index, Type parentType)
        {
            keys = keys ?? new string[conditions.Count];
            string key = keys[index];
            if (key == null)
            {
                key = "condition:" + Owner(node, parentType) + "." + node.Name + ":" + conditions[index].Name;
                keys[index] = key;
            }

            return key;
        }

        /// <summary>A note logged once per key; the node stops building the text once it has passed it on.</summary>
        private void Report(QuetzProperty node, int index, Type parentType, string format)
        {
            reported = reported ?? new bool[conditions.Count];
            if (reported[index])
            {
                return;
            }

            reported[index] = true;
            InvokeGuard.LogOnce(Key(node, index, parentType), Owner(node, parentType) + "." + node.Name + ": " + string.Format(format, conditions[index].Name));
        }

        private static string Owner(QuetzProperty node, Type parentType)
        {
            Type declaringType = node.Member?.Member?.DeclaringType;
            return TypeNames.Format(declaringType ?? parentType);
        }

        private static void Add(ref List<Condition> conditions, Condition condition)
        {
            conditions = conditions ?? new List<Condition>();
            conditions.Add(condition);
        }

        private enum ConditionKind
        {
            Show,
            Hide,
            Enable,
            Disable
        }

        private readonly struct Condition
        {
            public readonly ConditionKind Kind;
            public readonly string Name;
            public readonly object Value;

            public Condition(ConditionKind kind, string name, object value)
            {
                Kind = kind;
                Name = name;
                Value = value;
            }

            public bool HasValue => Value != null;
        }

        /// <summary>
        /// One condition read and its truthiness inside InvokeGuard through a delegate made once, so a Layout allocates no closure. The
        /// operands are taken into locals before project code runs, so a reentrant evaluation cannot change them.
        /// </summary>
        private sealed class GuardedCondition
        {
            private readonly Func<bool> call;
            private ResolvedMember member;
            private object parent;
            private bool hasValue;
            private object value;

            public GuardedCondition()
            {
                call = Call;
            }

            public bool TryEvaluate(ResolvedMember resolved, object instance, Condition condition, string key, out bool holds)
            {
                member = resolved;
                parent = instance;
                hasValue = condition.HasValue;
                value = condition.Value;
                bool succeeded = InvokeGuard.TryGet(call, key, out holds);
                member = null;
                parent = null;
                value = null;
                return succeeded;
            }

            private bool Call()
            {
                ResolvedMember resolved = member;
                object instance = parent;
                bool withValue = hasValue;
                object compareValue = value;
                return Truthiness.IsTrue(resolved.Read(instance), withValue, compareValue);
            }
        }
    }
}