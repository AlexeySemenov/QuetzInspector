using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>A compiled ValidateInput call that reads the member from its owner itself (serialized members: no boxing).</summary>
    internal delegate bool MemberValidatorCall(object owner, ref string message, ref InfoMessageType? severity);

    /// <summary>A compiled ValidateInput call over a value read elsewhere ([ShowInInspector] members: State.ReflectedValues, already boxed).</summary>
    internal delegate bool ValueValidatorCall(object owner, object value, ref string message, ref InfoMessageType? severity);

    /// <summary>
    /// The binding of one ValidateInput condition on an owner type (Decisions.md Q06): a compiled call of the validator method, or a compiled
    /// condition for an "@" text or a bool member. Built once per (owner type, member, value type, condition) for the domain; the calls run
    /// project code, so the caller runs them inside InvokeGuard. For the non-nullable message-type form the caller passes the attribute's
    /// MessageType in <c>severity</c>; for the nullable form null.
    /// </summary>
    internal sealed class ValidatorBinding
    {
        public enum Shape
        {
            Value,
            ValueMessage,
            ValueMessageType,
            ValueMessageNullableType,
            Expression,
            Condition
        }

        private static readonly Dictionary<(Type, MemberInfo, Type, string), ValidatorBinding> bindings =
            new Dictionary<(Type, MemberInfo, Type, string), ValidatorBinding>();

        private static readonly Dictionary<(Type, MemberInfo, Type, string), string> faults = new Dictionary<(Type, MemberInfo, Type, string), string>();

        private static readonly MethodInfo getValueOrDefault = typeof(InfoMessageType?).GetMethod(nameof(Nullable<InfoMessageType>.GetValueOrDefault), Type.EmptyTypes);

        public readonly Shape Kind;

        /// <summary>Built when the member is a field or property of the owner type; null otherwise.</summary>
        public readonly MemberValidatorCall CallOnMember;

        /// <summary>Always built; the owner is ignored by a static method.</summary>
        public readonly ValueValidatorCall CallOnValue;

        /// <summary>The validator method; null for <see cref="Shape.Expression"/> and <see cref="Shape.Condition"/>.</summary>
        public readonly MethodInfo Method;

        /// <summary>
        /// The compiled condition of <see cref="Shape.Expression"/> and <see cref="Shape.Condition"/>, whose false return means a null owner on
        /// the path (a fault, not a failed validation); null for the method shapes. The two calls read such a fault as valid.
        /// </summary>
        public readonly ExpressionReader<bool> Condition;

        private ValidatorBinding(Shape kind, MethodInfo method, MemberValidatorCall callOnMember, ValueValidatorCall callOnValue, ExpressionReader<bool> condition)
        {
            Kind = kind;
            Method = method;
            CallOnMember = callOnMember;
            CallOnValue = callOnValue;
            Condition = condition;
        }

        /// <summary>The binding for a value read elsewhere (no member read is compiled).</summary>
        public static ValidatorBinding Bind(Type ownerType, Type valueType, string condition, out string fault)
        {
            return Bind(ownerType, null, valueType, condition, out fault);
        }

        /// <summary>
        /// Methods named <paramref name="condition"/> on the owner's type chain, nearest level first; at one level the overload with the most
        /// parameters wins: (T, ref string, ref InfoMessageType?), (T, ref string, ref InfoMessageType), (T, ref string), (T). The first
        /// parameter binds by position whatever its name (Q06) when T is assignable from the member's declared type, or is object. An "@"
        /// text is a bool expression without the value (Expression); a bool field, property or parameterless method of that name is accepted
        /// as a plain condition (Condition, lenient). Otherwise null and a fault text. <paramref name="member"/>, a field or property of the
        /// owner type, lets <see cref="CallOnMember"/> read the value itself.
        /// </summary>
        public static ValidatorBinding Bind(Type ownerType, MemberInfo member, Type valueType, string condition, out string fault)
        {
            (Type, MemberInfo, Type, string) key = (ownerType, member, valueType, condition);
            if (bindings.TryGetValue(key, out ValidatorBinding cached))
            {
                fault = null;
                return cached;
            }

            if (faults.TryGetValue(key, out fault))
            {
                return null;
            }

            ValidatorBinding binding = Create(ownerType, member, valueType, condition ?? string.Empty, out fault);
            if (binding != null)
            {
                bindings.Add(key, binding);
            }
            else
            {
                faults.Add(key, fault);
            }

            return binding;
        }

        private static ValidatorBinding Create(Type ownerType, MemberInfo member, Type valueType, string condition, out string fault)
        {
            fault = null;
            if (ownerType == null || valueType == null)
            {
                fault = "no owner object";
                return null;
            }

            if (condition.Length > 0 && condition[0] == QuetzExpressionParser.Prefix)
            {
                return FromCondition(Shape.Expression, ExpressionCompiler.Condition(ownerType, condition, false, null), out fault);
            }

            foreach (MethodInfo method in MemberResolver.FindMethods(ownerType, condition))
            {
                // MemberResolver lists the nearest level first: the first level with a candidate decides.
                Shape? shape = BestShapeAtLevel(ownerType, condition, method.DeclaringType, valueType, out MethodInfo best);
                if (shape != null)
                {
                    return FromMethod(shape.Value, best, ownerType, member as FieldInfo, member as PropertyInfo, valueType);
                }
            }

            if (MemberResolver.TryFindValue(ownerType, condition, out ResolvedMember plain) && TypeOf(plain.Member) == typeof(bool))
            {
                return FromCondition(Shape.Condition, ExpressionCompiler.Condition(ownerType, condition, false, null), out fault);
            }

            fault = $"no method '{condition}' with a ValidateInput signature (bool {ExpressionCompiler.DisplayName(valueType)}[, ref string[, ref InfoMessageType]]) " +
                $"on {ExpressionCompiler.DisplayName(ownerType)}";
            return null;
        }

        private static Shape? BestShapeAtLevel(Type ownerType, string name, Type level, Type valueType, out MethodInfo best)
        {
            best = null;
            Shape? bestShape = null;
            foreach (MethodInfo method in MemberResolver.FindMethods(ownerType, name))
            {
                if (method.DeclaringType != level || method.ReturnType != typeof(bool))
                {
                    continue;
                }

                Shape? shape = ShapeOf(method, valueType);
                if (shape != null && (bestShape == null || shape.Value > bestShape.Value))
                {
                    bestShape = shape;
                    best = method;
                }
            }

            return bestShape;
        }

        private static Shape? ShapeOf(MethodInfo method, Type valueType)
        {
            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length == 0 || parameters.Length > 3)
            {
                return null;
            }

            Type first = parameters[0].ParameterType;
            if (first.IsByRef || !(first == typeof(object) || first.IsAssignableFrom(valueType)))
            {
                return null;
            }

            if (parameters.Length == 1)
            {
                return Shape.Value;
            }

            if (parameters[1].ParameterType != typeof(string).MakeByRefType())
            {
                return null;
            }

            if (parameters.Length == 2)
            {
                return Shape.ValueMessage;
            }

            Type third = parameters[2].ParameterType;
            if (third == typeof(InfoMessageType).MakeByRefType())
            {
                return Shape.ValueMessageType;
            }

            return third == typeof(InfoMessageType?).MakeByRefType() ? Shape.ValueMessageNullableType : (Shape?)null;
        }

        private static ValidatorBinding FromCondition(Shape shape, CompiledExpression<bool> compiled, out string fault)
        {
            if (compiled.Error != null)
            {
                fault = compiled.Error;
                return null;
            }

            fault = null;
            ExpressionReader<bool> read = compiled.Read;
            MemberValidatorCall onMember = (object owner, ref string message, ref InfoMessageType? severity) => !read(owner, out bool holds) || holds;
            ValueValidatorCall onValue = (object owner, object value, ref string message, ref InfoMessageType? severity) => !read(owner, out bool holds) || holds;
            return new ValidatorBinding(shape, null, onMember, onValue, read);
        }

        private static ValidatorBinding FromMethod(Shape shape, MethodInfo method, Type ownerType, FieldInfo field, PropertyInfo property, Type valueType)
        {
            MemberValidatorCall onMember = null;
            if (field != null || (property != null && property.GetGetMethod(true) != null))
            {
                Compile(shape, method, ownerType, field, property, out onMember, out _);
            }

            Compile(shape, method, ownerType, null, null, out _, out ValueValidatorCall onValue);
            return new ValidatorBinding(shape, method, onMember, onValue, null);
        }

        /// <summary>Compiles one of the two call forms; a body that will not compile falls back to MethodInfo.Invoke, logged once.</summary>
        private static void Compile(Shape shape, MethodInfo method, Type ownerType, FieldInfo field, PropertyInfo property, out MemberValidatorCall onMember,
            out ValueValidatorCall onValue)
        {
            onMember = null;
            onValue = null;
            bool memberForm = field != null || property != null;
            try
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                ParameterExpression value = Expression.Parameter(typeof(object), "value");
                ParameterExpression message = Expression.Parameter(typeof(string).MakeByRefType(), "message");
                ParameterExpression severity = Expression.Parameter(typeof(InfoMessageType?).MakeByRefType(), "severity");
                Type first = method.GetParameters()[0].ParameterType;
                Expression argument = memberForm ? FromMember(owner, ownerType, field, property, first) : FromValue(value, first);
                Expression instance = method.IsStatic ? null : Typed(owner, method.DeclaringType);
                Expression body;
                switch (shape)
                {
                    case Shape.Value:
                        body = Expression.Call(instance, method, argument);
                        break;
                    case Shape.ValueMessage:
                        body = Expression.Call(instance, method, argument, message);
                        break;
                    case Shape.ValueMessageNullableType:
                        body = Expression.Call(instance, method, argument, message, severity);
                        break;
                    default:
                        ParameterExpression type = Expression.Variable(typeof(InfoMessageType), "type");
                        ParameterExpression valid = Expression.Variable(typeof(bool), "valid");
                        body = Expression.Block(typeof(bool), new[] { type, valid },
                            Expression.Assign(type, Expression.Call(severity, getValueOrDefault)),
                            Expression.Assign(valid, Expression.Call(instance, method, argument, message, type)),
                            Expression.Assign(severity, Expression.Convert(type, typeof(InfoMessageType?))),
                            valid);
                        break;
                }

                if (memberForm)
                {
                    onMember = Expression.Lambda<MemberValidatorCall>(body, owner, message, severity).Compile();
                }
                else
                {
                    onValue = Expression.Lambda<ValueValidatorCall>(body, owner, value, message, severity).Compile();
                }

            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidProgramException)
            {
                InvokeGuard.LogOnce("validator-compile:" + ExpressionCompiler.DisplayName(method.DeclaringType) + "." + method.Name,
                    $"The ValidateInput method {ExpressionCompiler.DisplayName(method.DeclaringType)}.{method.Name} could not be compiled " +
                    $"({exception.GetType().Name}); it is called through reflection.");
                Reflected reflected = new Reflected(shape, method, field, property);
                if (memberForm)
                {
                    onMember = reflected.CallOnMember;
                }
                else
                {
                    onValue = reflected.CallOnValue;
                }
            }
        }

        private static Expression FromMember(ParameterExpression owner, Type ownerType, FieldInfo field, PropertyInfo property, Type parameterType)
        {
            Expression read;
            if (field != null)
            {
                read = Expression.Field(field.IsStatic ? null : Typed(owner, field.DeclaringType), field);
            }
            else
            {
                MethodInfo getter = property.GetGetMethod(true);
                read = Expression.Property(getter.IsStatic ? null : Typed(owner, property.DeclaringType), property);
            }

            return read.Type == parameterType ? read : Expression.Convert(read, parameterType);
        }

        // A null value for a value-type parameter passes its default rather than failing the unboxing.
        private static Expression FromValue(ParameterExpression value, Type parameterType)
        {
            if (parameterType == typeof(object))
            {
                return value;
            }

            if (!parameterType.IsValueType)
            {
                return Expression.TypeAs(value, parameterType);
            }

            return Expression.Condition(Expression.ReferenceEqual(value, Expression.Constant(null)), Expression.Default(parameterType),
                Expression.Convert(value, parameterType));
        }

        private static Expression Typed(ParameterExpression owner, Type type)
        {
            return type.IsValueType ? Expression.Unbox(owner, type) : (Expression)Expression.Convert(owner, type);
        }

        private static Type TypeOf(MemberInfo member)
        {
            switch (member)
            {
                case FieldInfo field:
                    return field.FieldType;
                case PropertyInfo property:
                    return property.PropertyType;
                case MethodInfo method:
                    return method.ReturnType;
                default:
                    return null;
            }
        }

        /// <summary>The reflection twin of a compiled call: one argument array per binding, reused (not reentrant-safe; a nested call gets its own).</summary>
        private sealed class Reflected
        {
            public readonly MemberValidatorCall CallOnMember;
            public readonly ValueValidatorCall CallOnValue;

            private readonly Shape shape;
            private readonly MethodInfo method;
            private readonly FieldInfo field;
            private readonly PropertyInfo property;
            private readonly object[] arguments;
            private bool inUse;

            public Reflected(Shape shape, MethodInfo method, FieldInfo field, PropertyInfo property)
            {
                this.shape = shape;
                this.method = method;
                this.field = field;
                this.property = property;
                arguments = new object[method.GetParameters().Length];
                CallOnMember = OnMember;
                CallOnValue = OnValue;
            }

            private bool OnMember(object owner, ref string message, ref InfoMessageType? severity)
            {
                object value = field != null ? field.GetValue(field.IsStatic ? null : owner) : property.GetValue(property.GetGetMethod(true).IsStatic ? null : owner, null);
                return OnValue(owner, value, ref message, ref severity);
            }

            private bool OnValue(object owner, object value, ref string message, ref InfoMessageType? severity)
            {
                object[] args = inUse ? new object[arguments.Length] : arguments;
                bool shared = !inUse;
                inUse = true;
                try
                {
                    args[0] = value;
                    if (args.Length > 1)
                    {
                        args[1] = message;
                    }

                    if (args.Length > 2)
                    {
                        args[2] = shape == Shape.ValueMessageType ? (object)severity.GetValueOrDefault() : severity;
                    }

                    bool valid = (bool)method.Invoke(method.IsStatic ? null : owner, args);
                    if (args.Length > 1)
                    {
                        message = args[1] as string;
                    }

                    if (args.Length > 2)
                    {
                        severity = args[2] is InfoMessageType type ? type : (InfoMessageType?)null;
                    }

                    return valid;
                }
                finally
                {
                    Array.Clear(args, 0, args.Length);
                    if (shared)
                    {
                        inUse = false;
                    }
                }
            }
        }
    }
}