using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.CSharp;

namespace PD.QuetzInspector.Migration.Analysis
{
    internal enum ConversionKind : byte
    {
        None,
        Identity,
        Implicit,

        /// <summary>The argument's type is not known, so the conversion is accepted without a check.</summary>
        Unchecked
    }

    /// <summary>
    /// The conversions from the C# specification that an attribute argument can use: identity, implicit numeric, implicit
    /// constant expression, constant zero to an enum, null to a reference type, and boxing to object.
    /// </summary>
    internal static class ImplicitConversions
    {
        private static readonly Dictionary<Type, Type[]> NumericTargets = new Dictionary<Type, Type[]>
        {
            { typeof(sbyte), new[] { typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal) } },
            {
                typeof(byte),
                new[] { typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) }
            },
            { typeof(short), new[] { typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal) } },
            { typeof(ushort), new[] { typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) } },
            { typeof(int), new[] { typeof(long), typeof(float), typeof(double), typeof(decimal) } },
            { typeof(uint), new[] { typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) } },
            { typeof(long), new[] { typeof(float), typeof(double), typeof(decimal) } },
            { typeof(ulong), new[] { typeof(float), typeof(double), typeof(decimal) } },
            { typeof(char), new[] { typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal) } },
            { typeof(float), new[] { typeof(double) } }
        };

        private static readonly Dictionary<Type, string> Keywords = new Dictionary<Type, string>
        {
            { typeof(object), "object" },
            { typeof(string), "string" },
            { typeof(bool), "bool" },
            { typeof(char), "char" },
            { typeof(sbyte), "sbyte" },
            { typeof(byte), "byte" },
            { typeof(short), "short" },
            { typeof(ushort), "ushort" },
            { typeof(int), "int" },
            { typeof(uint), "uint" },
            { typeof(long), "long" },
            { typeof(ulong), "ulong" },
            { typeof(float), "float" },
            { typeof(double), "double" },
            { typeof(decimal), "decimal" },
            { typeof(Type), "Type" }
        };

        /// <summary>How an inferred argument converts to a parameter or member type.</summary>
        public static ConversionKind Classify(ConstantValue value, Type target)
        {
            if (value.Kind == ConstantKind.Unknown)
            {
                return ConversionKind.Unchecked;
            }

            if (value.Kind == ConstantKind.Null)
            {
                return !target.IsValueType || Nullable.GetUnderlyingType(target) != null ? ConversionKind.Implicit : ConversionKind.None;
            }

            if (value.Kind == ConstantKind.Enum)
            {
                if (target.IsEnum && target.Name == value.EnumType)
                {
                    return HasEnumMember(value, target) ? ConversionKind.Identity : ConversionKind.None;
                }

                return target == typeof(object) || target == typeof(Enum) || target == typeof(ValueType) ? ConversionKind.Implicit : ConversionKind.None;
            }

            Type source = TypeOf(value.Kind);
            if (source == null)
            {
                return ConversionKind.Unchecked;
            }

            if (source == target)
            {
                return ConversionKind.Identity;
            }

            if (target == typeof(object))
            {
                return ConversionKind.Implicit;
            }

            if (target.IsEnum)
            {
                return value.IsZero ? ConversionKind.Implicit : ConversionKind.None;
            }

            if (IsNumericImplicit(source, target))
            {
                return ConversionKind.Implicit;
            }

            return IsConstantExpressionConversion(value, target) ? ConversionKind.Implicit : ConversionKind.None;
        }

        /// <summary>An implicit conversion between two types, as overload betterness compares parameter types.</summary>
        public static bool TypeConverts(Type from, Type to)
        {
            if (from == to || to == typeof(object))
            {
                return true;
            }

            if (IsNumericImplicit(from, to))
            {
                return true;
            }

            return !from.IsValueType && to.IsAssignableFrom(from);
        }

        public static Type TypeOf(ConstantKind kind)
        {
            switch (kind)
            {
                case ConstantKind.String:
                    return typeof(string);
                case ConstantKind.Bool:
                    return typeof(bool);
                case ConstantKind.Char:
                    return typeof(char);
                case ConstantKind.SByte:
                    return typeof(sbyte);
                case ConstantKind.Byte:
                    return typeof(byte);
                case ConstantKind.Short:
                    return typeof(short);
                case ConstantKind.UShort:
                    return typeof(ushort);
                case ConstantKind.Int:
                    return typeof(int);
                case ConstantKind.UInt:
                    return typeof(uint);
                case ConstantKind.Long:
                    return typeof(long);
                case ConstantKind.ULong:
                    return typeof(ulong);
                case ConstantKind.Float:
                    return typeof(float);
                case ConstantKind.Double:
                    return typeof(double);
                case ConstantKind.Decimal:
                    return typeof(decimal);
                case ConstantKind.Type:
                    return typeof(Type);
                default:
                    return null;
            }
        }

        /// <summary>The C# keyword of a type, or its simple name with generic arguments.</summary>
        public static string Describe(Type type)
        {
            if (type == null)
            {
                return "?";
            }

            if (Keywords.TryGetValue(type, out string keyword))
            {
                return keyword;
            }

            if (type.IsArray)
            {
                return Describe(type.GetElementType()) + "[]";
            }

            if (!type.IsGenericType)
            {
                return type.Name;
            }

            List<string> arguments = new List<string>();
            foreach (Type argument in type.GetGenericArguments())
            {
                arguments.Add(Describe(argument));
            }

            return AttributeCatalog.StripArity(type.Name) + "<" + string.Join(", ", arguments) + ">";
        }

        /// <summary>The kind of an argument as a message shows it: a type keyword, an enum type, or "?" when unknown.</summary>
        public static string Describe(ConstantValue value)
        {
            switch (value.Kind)
            {
                case ConstantKind.Enum:
                    return value.EnumMember != null ? value.EnumType + "." + value.EnumMember : value.EnumType;
                case ConstantKind.Unknown:
                    return "?";
                default:
                    return ConstantValue.KindName(value.Kind);
            }
        }

        /// <summary>A message for an enum member Quetz's enum does not have, or null when the member exists or is not known.</summary>
        public static string DescribeEnumMemberProblem(ConstantValue value, Type target)
        {
            if (value.Kind != ConstantKind.Enum || !target.IsEnum || target.Name != value.EnumType || HasEnumMember(value, target))
            {
                return null;
            }

            return $"{value.EnumType}.{value.EnumMember} is not a member of Quetz's {target.Name} ({string.Join(", ", Enum.GetNames(target))})";
        }

        private static bool HasEnumMember(ConstantValue value, Type target)
        {
            return value.EnumMember == null || Array.IndexOf(Enum.GetNames(target), value.EnumMember) >= 0;
        }

        private static bool IsNumericImplicit(Type source, Type target)
        {
            return NumericTargets.TryGetValue(source, out Type[] targets) && Array.IndexOf(targets, target) >= 0;
        }

        // An int constant converts to sbyte, byte, short, ushort, uint or ulong when its value fits; a long constant to ulong when
        // it is not negative.
        private static bool IsConstantExpressionConversion(ConstantValue value, Type target)
        {
            if (!value.HasValue)
            {
                return false;
            }

            decimal v = value.IntegerValue;
            if (value.Kind == ConstantKind.Int)
            {
                if (target == typeof(sbyte))
                {
                    return v >= sbyte.MinValue && v <= sbyte.MaxValue;
                }

                if (target == typeof(byte))
                {
                    return v >= byte.MinValue && v <= byte.MaxValue;
                }

                if (target == typeof(short))
                {
                    return v >= short.MinValue && v <= short.MaxValue;
                }

                if (target == typeof(ushort))
                {
                    return v >= ushort.MinValue && v <= ushort.MaxValue;
                }

                if (target == typeof(uint) || target == typeof(ulong))
                {
                    return v >= 0;
                }
            }

            return value.Kind == ConstantKind.Long && target == typeof(ulong) && v >= 0;
        }
    }
}