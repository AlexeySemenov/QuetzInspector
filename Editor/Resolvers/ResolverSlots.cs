using System;
using System.Globalization;
using PD.QuetzInspector.Editor.Utilities;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>
    /// The log keys of resolver slots, "slot:&lt;declaring type&gt;.&lt;member&gt;:&lt;Attribute&gt;.&lt;slot&gt;:&lt;text&gt;", and the attribute name
    /// a fault text starts with (Decisions.md K3).
    /// </summary>
    internal static class SlotKeys
    {
        private const string Prefix = "slot:";

        public static string Make(Type declaringType, string member, string attribute, string slot, string text)
        {
            return Prefix + TypeNames.Format(declaringType) + "." + member + ":" + attribute + "." + slot + ":" + text;
        }

        /// <summary>
        /// The key a text that does not bind logs its warning under. Each log cause of a key has its own entry in InvokeGuard's once-set:
        /// project code that throws logs its error under the key itself, so a throw after a warning still reaches the console (Decisions.md K3).
        /// </summary>
        public static string BindKey(string key)
        {
            return key + ":bind";
        }

        /// <summary>The key a null owner on the path logs its warning under (see <see cref="BindKey"/>).</summary>
        public static string MissingKey(string key)
        {
            return key + ":missing";
        }

        /// <summary>The attribute part of a key made by <see cref="Make"/>; "Attribute" for any other key.</summary>
        public static string AttributeOf(string key)
        {
            if (key == null || !key.StartsWith(Prefix, StringComparison.Ordinal))
            {
                return "Attribute";
            }

            int start = key.IndexOf(':', Prefix.Length);
            int end = start < 0 ? -1 : key.IndexOf('.', start + 1);
            return end > start + 1 ? key.Substring(start + 1, end - start - 1) : "Attribute";
        }
    }

    /// <summary>
    /// A compiled reader run inside InvokeGuard through a delegate made once, so an evaluation allocates no closure. The operands are taken
    /// into locals before project code runs, so a reentrant evaluation of the same slot cannot change them.
    /// </summary>
    internal sealed class GuardedReader<T>
    {
        private readonly Func<bool> call;
        private ExpressionReader<T> reader;
        private object context;
        private T result;

        public GuardedReader()
        {
            call = Call;
        }

        /// <summary>False when project code threw (logged once per key); <paramref name="present"/> false for a null owner on the path.</summary>
        public bool TryRead(ExpressionReader<T> read, object instance, string key, out bool present, out T value)
        {
            reader = read;
            context = instance;
            result = default;
            bool ran = InvokeGuard.TryGet(call, key, out present);
            value = ran && present ? result : default;
            reader = null;
            context = null;
            result = default;
            return ran;
        }

        private bool Call()
        {
            ExpressionReader<T> read = reader;
            object instance = context;
            bool present = read(instance, out T value);
            result = value;
            return present;
        }
    }

    /// <summary>A value's ToString inside InvokeGuard through a delegate made once.</summary>
    internal sealed class GuardedText
    {
        private readonly Func<string> call;
        private object value;

        public GuardedText()
        {
            call = Call;
        }

        public bool TryFormat(object instance, string key, out string text)
        {
            value = instance;
            bool ran = InvokeGuard.TryGet(call, key, out text);
            value = null;
            return ran;
        }

        private string Call()
        {
            object instance = value;
            return Convert.ToString(instance, CultureInfo.CurrentCulture) ?? string.Empty;
        }
    }

    /// <summary>
    /// The binding a slot holds for the parent type it last saw, and the fault texts for that type, each built once. A stable parent type
    /// costs no dictionary lookup per evaluation.
    /// </summary>
    internal abstract class SlotBase
    {
        protected readonly string Declared;
        protected readonly string LogKey;
        private readonly string faultPrefix;
        private readonly string bindKey;
        private readonly string missingKey;
        private Type boundType;
        private string bindFault;
        private string bindLog;
        private string missingFault;
        private string missingLog;
        private string threwFault;

        protected SlotBase(string declared, string logKey)
        {
            Declared = declared ?? string.Empty;
            LogKey = logKey ?? "slot:?";
            faultPrefix = SlotKeys.AttributeOf(LogKey) + " \"" + Declared + "\": ";
            bindKey = SlotKeys.BindKey(LogKey);
            missingKey = SlotKeys.MissingKey(LogKey);
        }

        /// <summary>The fault the last evaluation left, or null: tier 0 of the node's messages.</summary>
        public string LastFault { get; protected set; }

        /// <summary>True when the parent type changed since the last evaluation: the subclass binds again.</summary>
        protected bool Rebind(Type type)
        {
            if (type == boundType)
            {
                return false;
            }

            boundType = type;
            bindFault = null;
            bindLog = null;
            missingFault = null;
            missingLog = null;
            threwFault = null;
            return true;
        }

        /// <summary>A text that does not bind, logged once per key as a warning (under its own key, so a later throw is still logged).</summary>
        protected string BindFault(string error)
        {
            if (bindFault == null)
            {
                bindFault = faultPrefix + error;
                bindLog = bindFault + " (" + LogKey + ")";
            }

            InvokeGuard.LogOnce(bindKey, bindLog);
            return Fault(bindFault);
        }

        /// <summary>A null owner on the path, logged once per key as a warning (under its own key, so a later throw is still logged).</summary>
        protected string MissingFault()
        {
            if (missingLog == null)
            {
                missingFault = missingFault ?? faultPrefix + "a member on the path is null";
                missingLog = missingFault + " (" + LogKey + ")";
            }

            InvokeGuard.LogOnce(missingKey, missingLog);
            return Fault(missingFault);
        }

        /// <summary>Project code threw: InvokeGuard has logged it once as an error.</summary>
        protected string ThrewFault()
        {
            if (threwFault == null)
            {
                threwFault = faultPrefix + "threw an exception (see the console)";
            }

            return Fault(threwFault);
        }

        /// <summary>No owner to evaluate on (the parent could not be reached); not logged, since the node is not drawn either.</summary>
        protected string NoOwnerFault()
        {
            if (missingFault == null)
            {
                missingFault = faultPrefix + "a member on the path is null";
            }

            return Fault(missingFault);
        }

        private string Fault(string text)
        {
            LastFault = text;
            return text;
        }
    }

    /// <summary>
    /// Text an attribute takes as plain text, "$member" or "@expression" (InfoBox and ValidateInput messages, LabelText, Title/Subtitle,
    /// SuffixLabel, Button name, PropertyTooltip). Layout only. A string result as is, null as "", any other result its guarded ToString().
    /// </summary>
    internal sealed class StringSlot : SlotBase
    {
        private readonly bool isLiteral;
        private readonly GuardedReader<object> guard = new GuardedReader<object>();
        private readonly GuardedText formatter = new GuardedText();
        private CompiledExpression<object> bound;
        private string formatKey;

        private StringSlot(string declared, string logKey) : base(declared, logKey)
        {
            isLiteral = declared.Length == 0 || (declared[0] != '$' && declared[0] != QuetzExpressionParser.Prefix);
        }

        public bool IsLiteral => isLiteral;

        public string Literal => Declared;

        /// <summary>Null for a null text.</summary>
        public static StringSlot Create(string declared, string logKey)
        {
            return declared == null ? null : new StringSlot(declared, logKey);
        }

        public bool TryEvaluate(object parent, out string text, out string fault)
        {
            LastFault = null;
            fault = null;
            if (isLiteral)
            {
                text = Declared;
                return true;
            }

            text = string.Empty;
            if (parent == null)
            {
                fault = NoOwnerFault();
                return false;
            }

            if (Rebind(parent.GetType()))
            {
                bound = ExpressionCompiler.Value(parent.GetType(), Declared);
            }

            if (bound.Error != null)
            {
                fault = BindFault(bound.Error);
                return false;
            }

            if (!guard.TryRead(bound.Read, parent, LogKey, out bool present, out object value))
            {
                fault = ThrewFault();
                return false;
            }

            if (!present)
            {
                fault = MissingFault();
                return false;
            }

            if (value == null)
            {
                return true;
            }

            if (value is string direct)
            {
                text = direct;
                return true;
            }

            formatKey = formatKey ?? LogKey + ":ToString";
            if (!formatter.TryFormat(value, formatKey, out string formatted))
            {
                fault = ThrewFault();
                return false;
            }

            text = formatted;
            return true;
        }
    }

    /// <summary>ShowIf/HideIf/EnableIf/DisableIf, InfoBox.VisibleIf, a ValidateInput "@" condition: a member name or "@expression".</summary>
    internal sealed class ConditionSlot : SlotBase
    {
        private readonly bool hasCompareValue;
        private readonly object compareValue;
        private readonly GuardedReader<bool> guard = new GuardedReader<bool>();
        private CompiledExpression<bool> bound;

        private ConditionSlot(string declared, bool hasCompareValue, object compareValue, string logKey) : base(declared, logKey)
        {
            this.hasCompareValue = hasCompareValue;
            this.compareValue = compareValue;
        }

        /// <summary>Null for a null or empty text.</summary>
        public static ConditionSlot Create(string declared, bool hasCompareValue, object compareValue, string logKey)
        {
            return string.IsNullOrEmpty(declared) ? null : new ConditionSlot(declared, hasCompareValue, compareValue, logKey);
        }

        /// <summary>False on a fault: the caller leaves the member visible and enabled (Decisions.md K3).</summary>
        public bool TryEvaluate(object parent, out bool holds, out string fault)
        {
            LastFault = null;
            fault = null;
            holds = false;
            if (parent == null)
            {
                fault = NoOwnerFault();
                return false;
            }

            if (Rebind(parent.GetType()))
            {
                bound = ExpressionCompiler.Condition(parent.GetType(), Declared, hasCompareValue, compareValue);
            }

            if (bound.Error != null)
            {
                fault = BindFault(bound.Error);
                return false;
            }

            if (!guard.TryRead(bound.Read, parent, LogKey, out bool present, out holds))
            {
                fault = ThrewFault();
                return false;
            }

            if (!present)
            {
                fault = MissingFault();
                return false;
            }

            return true;
        }
    }

    /// <summary>A MinValue/MaxValue bound: the attribute's double, or "@expression" / a member name converted to double.</summary>
    internal sealed class NumberSlot : SlotBase
    {
        private readonly bool isConstant;
        private readonly double constant;
        private readonly GuardedReader<double> guard = new GuardedReader<double>();
        private CompiledExpression<double> bound;

        private NumberSlot(double constant) : base(string.Empty, null)
        {
            isConstant = true;
            this.constant = constant;
        }

        private NumberSlot(string expression, string logKey) : base(expression, logKey)
        {
        }

        public bool IsConstant => isConstant;

        public static NumberSlot Constant(double value)
        {
            return new NumberSlot(value);
        }

        public static NumberSlot Create(string expression, string logKey)
        {
            return new NumberSlot(expression, logKey);
        }

        public bool TryEvaluate(object parent, out double value, out string fault)
        {
            LastFault = null;
            fault = null;
            if (isConstant)
            {
                value = constant;
                return true;
            }

            value = 0d;
            if (parent == null)
            {
                fault = NoOwnerFault();
                return false;
            }

            if (Rebind(parent.GetType()))
            {
                bound = ExpressionCompiler.Number(parent.GetType(), Declared);
            }

            if (bound.Error != null)
            {
                fault = BindFault(bound.Error);
                return false;
            }

            if (!guard.TryRead(bound.Read, parent, LogKey, out bool present, out value))
            {
                fault = ThrewFault();
                return false;
            }

            if (!present)
            {
                fault = MissingFault();
                return false;
            }

            return true;
        }
    }

    /// <summary>An OnValueChanged "@expression" run for its side effect, per target; a "$" text is a fault.</summary>
    internal sealed class ActionSlot : SlotBase
    {
        private readonly GuardedReader<object> guard = new GuardedReader<object>();
        private CompiledExpression<object> bound;

        private ActionSlot(string declared, string logKey) : base(declared, logKey)
        {
        }

        public static ActionSlot Create(string declared, string logKey)
        {
            return string.IsNullOrEmpty(declared) ? null : new ActionSlot(declared, logKey);
        }

        /// <summary>Per-frame form: a throw is logged once per key.</summary>
        public bool TryInvoke(object parent, out string fault)
        {
            if (!TryBind(parent, out fault))
            {
                return false;
            }

            if (!guard.TryRead(bound.Read, parent, LogKey, out bool present, out _))
            {
                fault = ThrewFault();
                return false;
            }

            if (!present)
            {
                fault = MissingFault();
                return false;
            }

            return true;
        }

        /// <summary>A user's change ran it: a throw is logged every time, with <paramref name="context"/> (InvokeGuard.TryRunReported).</summary>
        public bool TryInvokeReported(object parent, string context, out string fault)
        {
            if (!TryBind(parent, out fault))
            {
                return false;
            }

            ExpressionReader<object> read = bound.Read;
            bool present = true;
            if (!InvokeGuard.TryRunReported(() => present = read(parent, out _), context))
            {
                fault = ThrewFault();
                return false;
            }

            if (!present)
            {
                fault = MissingFault();
                return false;
            }

            return true;
        }

        private bool TryBind(object parent, out string fault)
        {
            LastFault = null;
            fault = null;
            if (parent == null)
            {
                fault = NoOwnerFault();
                return false;
            }

            if (Rebind(parent.GetType()))
            {
                bound = ExpressionCompiler.Action(parent.GetType(), Declared);
            }

            if (bound.Error != null)
            {
                fault = BindFault(bound.Error);
                return false;
            }

            return true;
        }
    }

    /// <summary>A ValueDropdown getter: a member name or "@expression" whose value is enumerated by the caller.</summary>
    internal sealed class ValueSlot : SlotBase
    {
        private readonly GuardedReader<object> guard = new GuardedReader<object>();
        private CompiledExpression<object> bound;

        private ValueSlot(string declared, string logKey) : base(declared, logKey)
        {
        }

        public static ValueSlot Create(string declared, string logKey)
        {
            return string.IsNullOrEmpty(declared) ? null : new ValueSlot(declared, logKey);
        }

        public bool TryEvaluate(object parent, out object value, out string fault)
        {
            LastFault = null;
            fault = null;
            value = null;
            if (parent == null)
            {
                fault = NoOwnerFault();
                return false;
            }

            if (Rebind(parent.GetType()))
            {
                bound = Declared.Length > 0 && Declared[0] == QuetzExpressionParser.Prefix
                    ? ExpressionCompiler.Value(parent.GetType(), Declared)
                    : ExpressionCompiler.Member(parent.GetType(), Declared);
            }

            if (bound.Error != null)
            {
                fault = BindFault(bound.Error);
                return false;
            }

            if (!guard.TryRead(bound.Read, parent, LogKey, out bool present, out value))
            {
                fault = ThrewFault();
                return false;
            }

            if (!present)
            {
                fault = MissingFault();
                return false;
            }

            return true;
        }
    }
}