using System;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Values;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.State.Messages
{
    /// <summary>
    /// One attribute's contribution to a node's messages, evaluated on every Layout (Decisions.md Q06): no result is cached and nothing is
    /// written. A validator checks the targets in order and shows the first failing target's message (D5); it adds at most one message.
    /// </summary>
    internal abstract class MessageSource
    {
        protected MessageSource(int order)
        {
            Order = order;
        }

        /// <summary>The attribute's declaration index on the member.</summary>
        public int Order { get; }

        public abstract void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages);

        protected void AddFault(MessageBuffer messages, string text)
        {
            messages.Add(new Message(MessageKind.Fault, MessageTier.Fault, Order, InfoMessageType.Error, text));
        }

        protected void AddValidation(MessageBuffer messages, InfoMessageType severity, string text)
        {
            messages.Add(new Message(MessageKind.Validation, MessageTier.Validator, Order, severity, text));
        }

        /// <summary>How many targets a validator has to check: one when the node is not mixed and only the value decides.</summary>
        protected static int TargetsToCheck(QuetzProperty node, TargetValues values, bool valueOnly)
        {
            return valueOnly && !node.State.ValuesDiffer ? Math.Min(1, values.TargetCount) : values.TargetCount;
        }
    }

    /// <summary>
    /// Tier 0: the faults the member's conditions and its "$"/"@" label, tooltip, Title and SuffixLabel texts left this Layout, and the fault of
    /// the last read of its ValueDropdown items (Decisions.md K3).
    /// </summary>
    internal sealed class SlotFaultSource : MessageSource
    {
        public SlotFaultSource() : base(-1)
        {
        }

        public override void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages)
        {
            ConditionSet conditions = node.Conditions;
            if (conditions != null)
            {
                for (int i = 0; i < conditions.SlotCount; i++)
                {
                    string fault = conditions.GetSlot(i).LastFault;
                    if (fault != null)
                    {
                        AddFault(messages, fault);
                    }
                }
            }

            if (node.LabelSlot?.LastFault != null)
            {
                AddFault(messages, node.LabelSlot.LastFault);
            }

            if (node.TooltipSlot?.LastFault != null)
            {
                AddFault(messages, node.TooltipSlot.LastFault);
            }

            AttributeTexts texts = node.Texts;
            if (texts != null)
            {
                for (int i = 0; i < texts.Count; i++)
                {
                    string fault = texts.Slot(i)?.LastFault;
                    if (fault != null)
                    {
                        AddFault(messages, fault);
                    }
                }
            }

            if (node.DropdownFault != null)
            {
                // The last read of the ValueDropdown items; the structural terminal draws the member meanwhile.
                AddFault(messages, node.DropdownFault);
            }
        }
    }

    /// <summary>Tier 1: an InfoBox while its VisibleIf holds on the first target; a VisibleIf that faults shows the box and the fault.</summary>
    internal sealed class InfoBoxSource : MessageSource
    {
        private readonly InfoMessageType severity;
        private readonly StringSlot text;
        private readonly ConditionSlot visibleIf;

        public InfoBoxSource(InfoBoxAttribute attribute, int order, Type owner, string member) : base(order)
        {
            severity = attribute.InfoMessageType;
            text = StringSlot.Create(attribute.Message ?? string.Empty, SlotKeys.Make(owner, member, "InfoBox", "Message", attribute.Message));
            visibleIf = ConditionSlot.Create(attribute.VisibleIf, false, null, SlotKeys.Make(owner, member, "InfoBox", "VisibleIf", attribute.VisibleIf));
        }

        public override void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages)
        {
            object parent = null;
            if (visibleIf != null || !text.IsLiteral)
            {
                values.TryParent(0, out parent);
            }

            if (visibleIf != null)
            {
                if (visibleIf.TryEvaluate(parent, out bool holds, out string conditionFault))
                {
                    if (!holds)
                    {
                        return;
                    }
                }
                else
                {
                    AddFault(messages, conditionFault);
                }
            }

            if (!text.TryEvaluate(parent, out string shown, out string textFault))
            {
                AddFault(messages, textFault);
                return;
            }

            messages.Add(new Message(MessageKind.Info, MessageTier.InfoBox, Order, severity, shown));
        }
    }

    /// <summary>
    /// Tier 2: ValidateInput (Decisions.md Q06, D5). The four method signatures run through calls compiled once per owner type, an "@" text
    /// or a bool member as a condition; the method's message, or the attribute's default (a "$"/"@" text on that target's parent), or
    /// "Value is invalid for '&lt;Nice Name&gt;'"; its message type, or the attribute's. A binding or project-code failure is a tier-0 fault.
    /// </summary>
    internal sealed class ValidateInputSource : MessageSource
    {
        private readonly ValidateInputAttribute attribute;
        private readonly StringSlot defaultMessage;
        private readonly string condition;
        private readonly string key;
        private readonly string bindKey;
        private readonly string missingKey;
        private readonly string faultPrefix;
        private readonly string invalidText;
        private readonly GuardedValidator guard = new GuardedValidator();
        private readonly GuardedReader<bool> conditionGuard = new GuardedReader<bool>();
        private Type boundType;
        private ValidatorBinding binding;
        private string bindFault;
        private string missingFault;
        private string missingLog;
        private string threwFault;

        public ValidateInputSource(ValidateInputAttribute attribute, int order, Type owner, string member, string niceName) : base(order)
        {
            this.attribute = attribute;
            condition = attribute.Condition ?? string.Empty;
            key = SlotKeys.Make(owner, member, "ValidateInput", "Condition", condition);
            bindKey = SlotKeys.BindKey(key);
            missingKey = SlotKeys.MissingKey(key);
            faultPrefix = "ValidateInput \"" + condition + "\": ";
            defaultMessage = StringSlot.Create(attribute.DefaultMessage, SlotKeys.Make(owner, member, "ValidateInput", "DefaultMessage", attribute.DefaultMessage));
            invalidText = MessageTexts.Invalid(niceName);
        }

        public override void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages)
        {
            bool reflected = node.Kind == Tree.PropertyKind.Reflected;
            int count = values.TargetCount;
            for (int t = 0; t < count; t++)
            {
                if (!values.TryParent(t, out object parent) || parent == null)
                {
                    continue;
                }

                if (!Bind(node, parent.GetType(), reflected))
                {
                    AddFault(messages, bindFault);
                    return;
                }

                if (!Run(node, values, parent, t, reflected, out bool valid, out string message, out InfoMessageType severity, out string fault))
                {
                    AddFault(messages, fault);
                    return;
                }

                if (valid)
                {
                    if (binding.Method != null && binding.Method.IsStatic && !node.State.IsMixed)
                    {
                        // A static validator reads nothing per target but the value, which is the same on every target.
                        return;
                    }

                    continue;
                }

                if (string.IsNullOrEmpty(message))
                {
                    if (defaultMessage == null)
                    {
                        message = invalidText;
                    }
                    else if (!defaultMessage.TryEvaluate(parent, out message, out string textFault))
                    {
                        AddFault(messages, textFault);
                        return;
                    }
                }

                AddValidation(messages, severity, message);
                return;
            }
        }

        private bool Bind(QuetzProperty node, Type ownerType, bool reflected)
        {
            if (ownerType == boundType)
            {
                return binding != null;
            }

            boundType = ownerType;
            missingFault = null;
            missingLog = null;
            threwFault = null;
            System.Reflection.MemberInfo member = reflected ? null : node.Member?.Member;
            binding = ValidatorBinding.Bind(ownerType, member, node.ValueType ?? typeof(object), condition, out string fault);
            if (binding == null)
            {
                bindFault = faultPrefix + (fault ?? "it does not bind");
                InvokeGuard.LogOnce(bindKey, bindFault + " (" + key + ")");
            }

            return binding != null;
        }

        private bool Run(QuetzProperty node, TargetValues values, object parent, int target, bool reflected, out bool valid, out string message,
            out InfoMessageType severity, out string fault)
        {
            valid = true;
            message = null;
            severity = attribute.MessageType;
            fault = null;
            if (binding.Condition != null)
            {
                if (!conditionGuard.TryRead(binding.Condition, parent, key, out bool present, out bool holds))
                {
                    fault = threwFault ?? (threwFault = faultPrefix + "threw an exception (see the console)");
                    return false;
                }

                if (!present)
                {
                    if (missingLog == null)
                    {
                        // Built once per bound type: this runs on every Layout while the owner stays null (Decisions.md Q06).
                        missingFault = faultPrefix + "a member on the path is null";
                        missingLog = missingFault + " (" + key + ")";
                    }

                    fault = missingFault;
                    InvokeGuard.LogOnce(missingKey, missingLog);
                    return false;
                }

                valid = holds;
                return true;
            }

            InfoMessageType? passed = binding.Kind == ValidatorBinding.Shape.ValueMessageType ? attribute.MessageType : (InfoMessageType?)null;
            bool ran;
            if (!reflected && binding.CallOnMember != null)
            {
                ran = guard.TryRun(binding.CallOnMember, null, parent, null, passed, key, out valid);
            }
            else
            {
                object[] reflectedValues = node.State.ReflectedValues;
                object value = null;
                if (reflected)
                {
                    value = reflectedValues != null && target < reflectedValues.Length ? reflectedValues[target] : null;
                }
                else
                {
                    values.TryReference(target, out value);
                }

                ran = guard.TryRun(null, binding.CallOnValue, parent, value, passed, key, out valid);
            }

            if (!ran)
            {
                fault = threwFault ?? (threwFault = faultPrefix + "threw an exception (see the console)");
                return false;
            }

            message = guard.Message;
            severity = guard.Severity ?? attribute.MessageType;
            return true;
        }

        /// <summary>A compiled validator call inside InvokeGuard through a delegate made once, so a Layout allocates no closure.</summary>
        private sealed class GuardedValidator
        {
            private readonly Func<bool> call;
            private MemberValidatorCall onMember;
            private ValueValidatorCall onValue;
            private object owner;
            private object value;

            public GuardedValidator()
            {
                call = Call;
            }

            public string Message { get; private set; }

            public InfoMessageType? Severity { get; private set; }

            public bool TryRun(MemberValidatorCall member, ValueValidatorCall direct, object instance, object argument, InfoMessageType? severity, string key, out bool valid)
            {
                onMember = member;
                onValue = direct;
                owner = instance;
                value = argument;
                Message = null;
                Severity = severity;
                bool ran = InvokeGuard.TryGet(call, key, out valid);
                onMember = null;
                onValue = null;
                owner = null;
                value = null;
                if (!ran)
                {
                    valid = true;
                }

                return ran;
            }

            private bool Call()
            {
                MemberValidatorCall member = onMember;
                ValueValidatorCall direct = onValue;
                object instance = owner;
                object argument = value;
                string message = null;
                InfoMessageType? severity = Severity;
                bool valid = member != null ? member(instance, ref message, ref severity) : direct(instance, argument, ref message, ref severity);
                Message = message;
                Severity = severity;
                return valid;
            }
        }
    }

    /// <summary>Tier 2: Required (Q05): a null or missing Unity object, a null or empty string, any other null reference. Value types never fail.</summary>
    internal sealed class RequiredSource : MessageSource
    {
        private readonly string text;
        private readonly bool isObject;
        private readonly bool isString;

        public RequiredSource(int order, Type valueType, string niceName) : base(order)
        {
            text = MessageTexts.Required(niceName);
            isObject = typeof(Object).IsAssignableFrom(valueType);
            isString = valueType == typeof(string);
        }

        public static bool Applies(Type valueType)
        {
            return valueType != null && !valueType.IsValueType;
        }

        public override void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages)
        {
            int count = TargetsToCheck(node, values, true);
            for (int t = 0; t < count; t++)
            {
                if (Missing(values, t))
                {
                    AddValidation(messages, InfoMessageType.Error, text);
                    return;
                }
            }
        }

        private bool Missing(TargetValues values, int target)
        {
            if (isObject)
            {
                return values.TryObject(target, out Object reference) && reference == null;
            }

            if (isString)
            {
                return values.TryText(target, out string value) && string.IsNullOrEmpty(value);
            }

            return values.TryReference(target, out object other) && other == null;
        }
    }

    /// <summary>
    /// Tier 2: MinValue and MaxValue as one message at the first declared bound (Q02, Q05). A scalar shows the MinValue text when it is
    /// below (so MinValue wins when both fail), else the MaxValue text; a vector one line per failing component, x y z w. A faulted bound
    /// checks nothing and shows its fault.
    /// </summary>
    internal sealed class BoundsSource : MessageSource
    {
        private readonly ClampRule bounds;
        private readonly Type valueType;
        private readonly int componentCount;
        private readonly bool wholeComponents;
        private readonly double[] components = new double[4];
        private readonly double[] lastComponents = new double[4];
        private readonly int[] failing = new int[4];
        private readonly int[] lastFailing = new int[4];
        private string lastText;
        private bool lastMinimum;
        private double lastBound;
        private double lastValue;
        private double lastLow;
        private double lastHigh;

        public BoundsSource(ClampRule bounds, Type valueType) : base(bounds.Order)
        {
            this.bounds = bounds;
            this.valueType = valueType;
            componentCount = CompiledAccessors.ComponentCount(valueType);
            wholeComponents = valueType == typeof(UnityEngine.Vector2Int) || valueType == typeof(UnityEngine.Vector3Int);
        }

        public override void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages)
        {
            int count = bounds.IsConstant ? TargetsToCheck(node, values, true) : values.TargetCount;
            for (int t = 0; t < count; t++)
            {
                object parent = null;
                if (!bounds.IsConstant && (!values.TryParent(t, out parent) || parent == null))
                {
                    continue;
                }

                if (!bounds.TryBounds(parent, out double low, out double high, out string fault))
                {
                    AddFault(messages, fault);
                    return;
                }

                string text = componentCount > 0 ? CheckVector(values, t, low, high) : CheckScalar(values, t, low, high);
                if (text != null)
                {
                    AddValidation(messages, InfoMessageType.Error, text);
                    return;
                }
            }
        }

        private string CheckScalar(TargetValues values, int target, double low, double high)
        {
            if (!values.TryNumber(target, out double value))
            {
                return null;
            }

            bool minimum;
            double bound;
            if (value < low)
            {
                minimum = true;
                bound = low;
            }
            else if (value > high)
            {
                minimum = false;
                bound = high;
            }
            else
            {
                return null;
            }

            if (lastText == null || lastMinimum != minimum || !lastBound.Equals(bound) || !lastValue.Equals(value))
            {
                lastText = MessageTexts.Scalar(minimum, bound, value, valueType);
                lastMinimum = minimum;
                lastBound = bound;
                lastValue = value;
            }

            return lastText;
        }

        private string CheckVector(TargetValues values, int target, double low, double high)
        {
            if (!values.TryVector(target, components))
            {
                return null;
            }

            bool any = false;
            bool same = lastText != null && lastLow.Equals(low) && lastHigh.Equals(high);
            for (int i = 0; i < componentCount; i++)
            {
                double value = components[i];
                failing[i] = value < low ? -1 : value > high ? 1 : 0;
                any |= failing[i] != 0;
                same &= failing[i] == lastFailing[i] && (failing[i] == 0 || value.Equals(lastComponents[i]));
            }

            if (!any)
            {
                return null;
            }

            if (!same)
            {
                lastText = MessageTexts.Vector(failing, componentCount, components, low, high, wholeComponents);
                lastLow = low;
                lastHigh = high;
                for (int i = 0; i < componentCount; i++)
                {
                    lastFailing[i] = failing[i];
                    lastComponents[i] = components[i];
                }
            }

            return lastText;
        }
    }

    /// <summary>Tier 2: AssetsOnly: a reference that is not a persistent asset (a scene object); a null reference is silent (Decisions.md, K19).</summary>
    internal sealed class AssetsOnlySource : MessageSource
    {
        private Object lastObject;
        private string lastName;
        private string lastText;

        public AssetsOnlySource(int order) : base(order)
        {
        }

        public override void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages)
        {
            int count = TargetsToCheck(node, values, true);
            for (int t = 0; t < count; t++)
            {
                if (!values.TryObject(t, out Object reference) || reference == null || EditorUtility.IsPersistent(reference))
                {
                    continue;
                }

                string name = reference.name;
                if (!ReferenceEquals(lastObject, reference) || !string.Equals(lastName, name, StringComparison.Ordinal))
                {
                    lastObject = reference;
                    lastName = name;
                    lastText = MessageTexts.NotAnAsset(reference);
                }

                AddValidation(messages, InfoMessageType.Error, lastText);
                return;
            }
        }
    }

    /// <summary>Tier 2: MinMaxSlider (Q03): "Number is not in range." while either component is outside the limits; min above max alone is fine.</summary>
    internal sealed class MinMaxRangeSource : MessageSource
    {
        private readonly float minimum;
        private readonly float maximum;
        private readonly double[] components = new double[4];

        public MinMaxRangeSource(MinMaxSliderAttribute attribute, int order) : base(order)
        {
            minimum = attribute.MinValue;
            maximum = attribute.MaxValue;
        }

        public override void Collect(QuetzProperty node, TargetValues values, MessageBuffer messages)
        {
            int count = TargetsToCheck(node, values, true);
            for (int t = 0; t < count; t++)
            {
                if (!values.TryVector(t, components))
                {
                    continue;
                }

                if (components[0] < minimum || components[0] > maximum || components[1] < minimum || components[1] > maximum)
                {
                    AddValidation(messages, InfoMessageType.Error, MessageTexts.NotInRange);
                    return;
                }
            }
        }
    }
}