using System;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;

namespace PD.QuetzInspector.Editor.Values
{
    /// <summary>
    /// MinValue and MaxValue on a numeric scalar or vector member (Decisions.md, D1, Q02): the write sites clamp an edited value before they
    /// write it, and viewing never clamps, so an out-of-range value that is only drawn is never written. The two bounds are the attribute's
    /// double or an "@expression" / member name (NumberSlot); the validators read the same slots for their messages.
    /// </summary>
    internal sealed class ClampRule
    {
        /// <summary>MinValue's bound; null when the member has none.</summary>
        public readonly NumberSlot Min;

        /// <summary>MaxValue's bound; null when the member has none.</summary>
        public readonly NumberSlot Max;

        /// <summary>The first bound attribute's declaration index on the member: where the bounds' message sits among the validators.</summary>
        public readonly int Order;

        private ClampRule(NumberSlot min, NumberSlot max, int order)
        {
            Min = min;
            Max = max;
            Order = order;
        }

        /// <summary>Whether both bounds are attribute constants, so every target has the same bounds.</summary>
        public bool IsConstant => (Min == null || Min.IsConstant) && (Max == null || Max.IsConstant);

        /// <summary>A numeric scalar or vector member (int, long, the small integers, float, double, Vector2/3/4, Vector2Int/3Int) with MinValue or MaxValue.</summary>
        public static ClampRule For(QuetzProperty node)
        {
            MemberEntry member = node.Member;
            if (member == null || member.Attributes == null || !Applies(node))
            {
                return null;
            }

            NumberSlot min = null;
            NumberSlot max = null;
            int order = -1;
            Type owner = member.Member?.DeclaringType;
            Attribute[] attributes = member.Attributes;
            for (int i = 0; i < attributes.Length; i++)
            {
                switch (attributes[i])
                {
                    case MinValueAttribute minimum when min == null:
                        min = minimum.Expression != null
                            ? NumberSlot.Create(minimum.Expression, SlotKeys.Make(owner, member.Name, "MinValue", "Expression", minimum.Expression))
                            : NumberSlot.Constant(minimum.MinValue);
                        order = order < 0 ? i : order;
                        break;
                    case MaxValueAttribute maximum when max == null:
                        max = maximum.Expression != null
                            ? NumberSlot.Create(maximum.Expression, SlotKeys.Make(owner, member.Name, "MaxValue", "Expression", maximum.Expression))
                            : NumberSlot.Constant(maximum.MaxValue);
                        order = order < 0 ? i : order;
                        break;
                }
            }

            return min == null && max == null ? null : new ClampRule(min, max, order);
        }

        /// <summary>
        /// The bounds on <paramref name="parent"/>. False with <paramref name="fault"/> when a bound faulted: a faulted bound neither clamps
        /// nor checks anything.
        /// </summary>
        public bool TryBounds(object parent, out double low, out double high, out string fault)
        {
            low = double.NegativeInfinity;
            high = double.PositiveInfinity;
            fault = null;
            if (Min != null && !Min.TryEvaluate(parent, out low, out fault))
            {
                low = double.NegativeInfinity;
                return false;
            }

            if (Max != null && !Max.TryEvaluate(parent, out high, out fault))
            {
                high = double.PositiveInfinity;
                return false;
            }

            return true;
        }

        /// <summary>
        /// D1: an edited value is clamped every time it is written. Crossed bounds: min first, then max, so max wins (Q02). The bounds are read
        /// on the first target's parent because one value is written to every target (Q02). A faulted bound does not clamp.
        /// </summary>
        public double Clamp(QuetzProperty node, double edited)
        {
            if (!Bounds(node, out double low, out double high))
            {
                return edited;
            }

            double result = edited;
            if (result < low)
            {
                result = low;
            }

            if (result > high)
            {
                result = high;
            }

            return result;
        }

        /// <summary>Integers: a minimum rounds up, a maximum rounds down, so the stored value meets its bound.</summary>
        public long ClampWhole(QuetzProperty node, long edited)
        {
            if (!Bounds(node, out double low, out double high))
            {
                return edited;
            }

            long result = edited;
            if (result < low)
            {
                result = ToLong(Math.Ceiling(low));
            }

            if (result > high)
            {
                result = ToLong(Math.Floor(high));
            }

            return result;
        }

        /// <summary>An int write: <see cref="ClampWhole"/> kept inside int's range.</summary>
        public int ClampInt(QuetzProperty node, int edited)
        {
            long clamped = ClampWhole(node, edited);
            return clamped < int.MinValue ? int.MinValue : clamped > int.MaxValue ? int.MaxValue : (int)clamped;
        }

        /// <summary>A float write: <see cref="Clamp"/> converted back to float.</summary>
        public float ClampFloat(QuetzProperty node, float edited)
        {
            return (float)Clamp(node, edited);
        }

        private bool Bounds(QuetzProperty node, out double low, out double high)
        {
            object parent = null;
            if (!IsConstant)
            {
                PropertyPathWalker.TryGetParent(node, 0, out parent);
            }

            return TryBounds(parent, out low, out high, out _);
        }

        private static long ToLong(double value)
        {
            if (value <= long.MinValue)
            {
                return long.MinValue;
            }

            return value >= long.MaxValue ? long.MaxValue : (long)value;
        }

        private static bool Applies(QuetzProperty node)
        {
            // A list element and a managed reference's member clamp like any other number (Decisions.md, K19, K33); a collection node never does.
            switch (node.Kind)
            {
                case PropertyKind.List:
                case PropertyKind.ManagedReference:
                case PropertyKind.InlineEditor:
                case PropertyKind.Method:
                case PropertyKind.Group:
                case PropertyKind.Composite:
                case PropertyKind.RectFoldout:
                    return false;
            }

            return IsNumber(node.ValueType) || CompiledAccessors.ComponentCount(node.ValueType) > 0;
        }

        public static bool IsNumber(Type type)
        {
            return type == typeof(int) || type == typeof(float) || type == typeof(double) || type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
                type == typeof(sbyte) || type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong);
        }
    }
}