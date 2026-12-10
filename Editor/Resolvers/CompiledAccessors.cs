using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>Fills <paramref name="components"/> (length 4 or more) with a vector member's components; false for a null owner.</summary>
    internal delegate bool VectorReader(object owner, double[] components);

    /// <summary>
    /// Compiled reads of serialized and reflected members, so Layout runs no FieldInfo/PropertyInfo reflection: the chain of fields from a
    /// target to a node's parent (struct steps read boxed copies, as FieldInfo.GetValue does), a member's value as an object, and typed reads
    /// (number, vector components, Unity object, string) that box nothing. Each is compiled once per chain or member for the domain; a body
    /// that will not compile reads through reflection, logged once. Property getters are project code: call their readers inside InvokeGuard.
    /// </summary>
    internal static class CompiledAccessors
    {
        private static readonly ExpressionReader<object> identity = Identity;
        private static readonly Dictionary<ChainKey, ExpressionReader<object>> chains = new Dictionary<ChainKey, ExpressionReader<object>>();
        private static readonly Dictionary<MemberInfo, ExpressionReader<object>> values = new Dictionary<MemberInfo, ExpressionReader<object>>();
        private static readonly Dictionary<MemberInfo, ExpressionReader<double>> numbers = new Dictionary<MemberInfo, ExpressionReader<double>>();
        private static readonly Dictionary<MemberInfo, VectorReader> vectors = new Dictionary<MemberInfo, VectorReader>();
        private static readonly Dictionary<MemberInfo, ExpressionReader<Object>> objects = new Dictionary<MemberInfo, ExpressionReader<Object>>();
        private static readonly Dictionary<MemberInfo, ExpressionReader<string>> texts = new Dictionary<MemberInfo, ExpressionReader<string>>();
        private static readonly Dictionary<TargetKey, ExpressionReader<double>> numbersFromTarget = new Dictionary<TargetKey, ExpressionReader<double>>();
        private static readonly Dictionary<TargetKey, ExpressionReader<Object>> objectsFromTarget = new Dictionary<TargetKey, ExpressionReader<Object>>();
        private static readonly Dictionary<TargetKey, ExpressionReader<string>> textsFromTarget = new Dictionary<TargetKey, ExpressionReader<string>>();
        private static readonly Dictionary<TargetKey, ExpressionReader<object>> valuesFromTarget = new Dictionary<TargetKey, ExpressionReader<object>>();
        private static readonly Dictionary<TargetKey, VectorReader> vectorsFromTarget = new Dictionary<TargetKey, VectorReader>();
        private static readonly string[] componentNames = { "x", "y", "z", "w" };

        /// <summary>How many readers would not compile and read through reflection instead.</summary>
        public static int FallbackCount { get; private set; }

        /// <summary>From a target object to the parent the chain's last field lives on; false when an owner on the way is null.</summary>
        public static ExpressionReader<object> ParentChain(FieldInfo[] chain)
        {
            if (chain == null || chain.Length == 0)
            {
                return identity;
            }

            ChainKey key = new ChainKey(chain);
            if (!chains.TryGetValue(key, out ExpressionReader<object> reader))
            {
                reader = CompileChain(chain);
                chains.Add(key, reader);
            }

            return reader;
        }

        /// <summary>A field's or readable property's value on its owner, boxed when it is a value type; a static member ignores the owner.</summary>
        public static ExpressionReader<object> MemberValue(MemberInfo member)
        {
            if (!values.TryGetValue(member, out ExpressionReader<object> reader))
            {
                reader = Compile<object>(member, read => read.Type == typeof(object) ? read : Expression.Convert(read, typeof(object)),
                    raw => raw);
                values.Add(member, reader);
            }

            return reader;
        }

        /// <summary>A numeric scalar member converted to double (int, long, the small integers, float, double); null for any other type.</summary>
        public static ExpressionReader<double> Number(MemberInfo member)
        {
            if (!numbers.TryGetValue(member, out ExpressionReader<double> reader))
            {
                reader = IsNumber(TypeOf(member)) ? Compile<double>(member, read => Expression.Convert(read, typeof(double)), raw => Convert.ToDouble(raw, CultureInfo.InvariantCulture)) : null;
                numbers.Add(member, reader);
            }

            return reader;
        }

        /// <summary>A Vector2/3/4 or Vector2Int/3Int member's components as doubles, x y z w; null for any other type.</summary>
        public static VectorReader Vector(MemberInfo member)
        {
            if (!vectors.TryGetValue(member, out VectorReader reader))
            {
                reader = ComponentCount(TypeOf(member)) > 0 ? CompileVector(member) : null;
                vectors.Add(member, reader);
            }

            return reader;
        }

        /// <summary>A UnityEngine.Object member by reference; null for any other type.</summary>
        public static ExpressionReader<Object> UnityObject(MemberInfo member)
        {
            if (!objects.TryGetValue(member, out ExpressionReader<Object> reader))
            {
                reader = typeof(Object).IsAssignableFrom(TypeOf(member))
                    ? Compile<Object>(member, read => Expression.Convert(read, typeof(Object)), raw => raw as Object)
                    : null;
                objects.Add(member, reader);
            }

            return reader;
        }

        /// <summary>A string member; null for any other type.</summary>
        public static ExpressionReader<string> Text(MemberInfo member)
        {
            if (!texts.TryGetValue(member, out ExpressionReader<string> reader))
            {
                reader = TypeOf(member) == typeof(string) ? Compile<string>(member, read => read, raw => raw as string) : null;
                texts.Add(member, reader);
            }

            return reader;
        }

        /// <summary>
        /// <see cref="Number"/> read straight from a target through the parent <paramref name="chain"/> (PropertyPathWalker.ParentFields): no
        /// struct parent is boxed on the way. Null for a member that is not a numeric scalar.
        /// </summary>
        public static ExpressionReader<double> NumberFromTarget(FieldInfo[] chain, MemberInfo member)
        {
            return FromTarget(numbersFromTarget, chain, member, IsNumber(TypeOf(member)), read => Expression.Convert(read, typeof(double)), Number);
        }

        /// <summary><see cref="UnityObject"/> read straight from a target through the parent chain; null for any other type.</summary>
        public static ExpressionReader<Object> UnityObjectFromTarget(FieldInfo[] chain, MemberInfo member)
        {
            return FromTarget(objectsFromTarget, chain, member, typeof(Object).IsAssignableFrom(TypeOf(member)), read => Expression.Convert(read, typeof(Object)), UnityObject);
        }

        /// <summary><see cref="Text"/> read straight from a target through the parent chain; null for any other type.</summary>
        public static ExpressionReader<string> TextFromTarget(FieldInfo[] chain, MemberInfo member)
        {
            return FromTarget(textsFromTarget, chain, member, TypeOf(member) == typeof(string), read => read, Text);
        }

        /// <summary><see cref="MemberValue"/> read straight from a target through the parent chain (boxed only when the member is a value type).</summary>
        public static ExpressionReader<object> ValueFromTarget(FieldInfo[] chain, MemberInfo member)
        {
            return FromTarget(valuesFromTarget, chain, member, TypeOf(member) != null,
                read => read.Type == typeof(object) ? read : Expression.Convert(read, typeof(object)), MemberValue);
        }

        /// <summary><see cref="Vector"/> read straight from a target through the parent chain; null for any other type.</summary>
        public static VectorReader VectorFromTarget(FieldInfo[] chain, MemberInfo member)
        {
            TargetKey key = new TargetKey(chain, member);
            if (vectorsFromTarget.TryGetValue(key, out VectorReader reader))
            {
                return reader;
            }

            int count = ComponentCount(TypeOf(member));
            if (count == 0 || chain == null)
            {
                vectorsFromTarget.Add(key, null);
                return null;
            }

            try
            {
                reader = (VectorReader)CompileFromTarget(chain, member, typeof(double[]), (read, components) =>
                {
                    ParameterExpression vector = Expression.Variable(read.Type, "vector");
                    List<Expression> steps = new List<Expression> { Expression.Assign(vector, read) };
                    for (int i = 0; i < count; i++)
                    {
                        steps.Add(Expression.Assign(Expression.ArrayAccess(components, Expression.Constant(i)),
                            Expression.Convert(Expression.PropertyOrField(vector, componentNames[i]), typeof(double))));
                    }

                    return Expression.Block(new[] { vector }, steps);
                });
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidProgramException)
            {
                LogFallback(member, exception);
                ExpressionReader<object> parent = ParentChain(chain);
                VectorReader onParent = Vector(member);
                reader = (object target, double[] components) => parent(target, out object owner) && onParent(owner, components);
            }

            vectorsFromTarget.Add(key, reader);
            return reader;
        }

        private static ExpressionReader<T> FromTarget<T>(Dictionary<TargetKey, ExpressionReader<T>> cache, FieldInfo[] chain, MemberInfo member, bool applies,
            Func<Expression, Expression> convert, Func<MemberInfo, ExpressionReader<T>> onParent)
        {
            TargetKey key = new TargetKey(chain, member);
            if (cache.TryGetValue(key, out ExpressionReader<T> reader))
            {
                return reader;
            }

            if (!applies || chain == null)
            {
                cache.Add(key, null);
                return null;
            }

            try
            {
                reader = (ExpressionReader<T>)CompileFromTarget(chain, member, typeof(T).MakeByRefType(), (read, value) => Expression.Assign(value, convert(read)));
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidProgramException)
            {
                LogFallback(member, exception);
                ExpressionReader<object> parent = ParentChain(chain);
                ExpressionReader<T> memberReader = onParent(member);
                reader = (object target, out T value) =>
                {
                    value = default;
                    return parent(target, out object owner) && memberReader(owner, out value);
                };
            }

            cache.Add(key, reader);
            return reader;
        }

        /// <summary>The number of components of a vector type the typed reader handles; 0 for any other type.</summary>
        public static int ComponentCount(Type type)
        {
            if (type == typeof(Vector2) || type == typeof(Vector2Int))
            {
                return 2;
            }

            if (type == typeof(Vector3) || type == typeof(Vector3Int))
            {
                return 3;
            }

            return type == typeof(Vector4) ? 4 : 0;
        }

        private static bool Identity(object context, out object value)
        {
            value = context;
            return true;
        }

        private static ExpressionReader<object> CompileChain(FieldInfo[] chain)
        {
            try
            {
                ParameterExpression target = Expression.Parameter(typeof(object), "target");
                ParameterExpression output = Expression.Parameter(typeof(object).MakeByRefType(), "parent");
                LabelTarget done = Expression.Label(typeof(bool), "done");
                Expression missing = Expression.Block(Expression.Assign(output, Expression.Constant(null)), Expression.Return(done, Expression.Constant(false)));
                List<ParameterExpression> variables = new List<ParameterExpression>();
                List<Expression> body = new List<Expression>();
                Expression current = AppendChain(target, chain, missing, variables, body);
                body.Add(Expression.Assign(output, Expression.Convert(current, typeof(object))));
                body.Add(Expression.Label(done, Expression.Constant(true)));
                return Expression.Lambda<ExpressionReader<object>>(Expression.Block(typeof(bool), variables, body), target, output).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidProgramException)
            {
                LogFallback(chain[chain.Length - 1], exception);
                return new ReflectedChain(chain).Read;
            }
        }

        /// <summary>The chain's field reads from <paramref name="start"/>; a struct step is copied into a local, never boxed.</summary>
        private static Expression AppendChain(Expression start, FieldInfo[] chain, Expression missing, List<ParameterExpression> variables, List<Expression> body)
        {
            Expression current = start;
            for (int i = 0; i < chain.Length; i++)
            {
                FieldInfo field = chain[i];
                Expression owner = field.IsStatic ? null : OwnerAs(current, field.DeclaringType, missing, variables, body);
                ParameterExpression step = Expression.Variable(field.FieldType);
                variables.Add(step);
                body.Add(Expression.Assign(step, Expression.Field(owner, field)));
                if (!field.FieldType.IsValueType)
                {
                    body.Add(Expression.IfThen(Expression.ReferenceEqual(step, Expression.Constant(null, field.FieldType)), missing));
                }

                current = step;
            }

            return current;
        }

        /// <summary><paramref name="current"/> as <paramref name="declaring"/>: unboxed from object, or cast with a type check.</summary>
        private static Expression OwnerAs(Expression current, Type declaring, Expression missing, List<ParameterExpression> variables, List<Expression> body)
        {
            if (declaring.IsAssignableFrom(current.Type))
            {
                return current;
            }

            if (declaring.IsValueType)
            {
                return Expression.Unbox(current, declaring);
            }

            // A managed reference may hold another type than the one this chain was built for: missing, not an exception.
            ParameterExpression cast = Expression.Variable(declaring);
            variables.Add(cast);
            body.Add(Expression.Assign(cast, Expression.TypeAs(current, declaring)));
            body.Add(Expression.IfThen(Expression.ReferenceEqual(cast, Expression.Constant(null, declaring)), missing));
            return cast;
        }

        /// <summary>
        /// A member read from a target object through its parent chain in one compiled body: a struct owner on the way is read in place, so a
        /// typed read (number, vector, object, text) boxes nothing. False when an owner on the way is null.
        /// </summary>
        private static Delegate CompileFromTarget(FieldInfo[] chain, MemberInfo member, Type output, Func<Expression, ParameterExpression, Expression> finish)
        {
            ParameterExpression target = Expression.Parameter(typeof(object), "target");
            ParameterExpression result = Expression.Parameter(output, "value");
            LabelTarget done = Expression.Label(typeof(bool), "done");
            Expression missing = output.IsByRef
                ? Expression.Block(Expression.Assign(result, Expression.Default(output.GetElementType())), Expression.Return(done, Expression.Constant(false)))
                : (Expression)Expression.Return(done, Expression.Constant(false));
            List<ParameterExpression> variables = new List<ParameterExpression>();
            List<Expression> body = new List<Expression>();
            Expression current = AppendChain(target, chain, missing, variables, body);
            Expression read;
            if (member is FieldInfo field)
            {
                read = Expression.Field(field.IsStatic ? null : OwnerAs(current, field.DeclaringType, missing, variables, body), field);
            }
            else
            {
                PropertyInfo property = (PropertyInfo)member;
                read = Expression.Property(property.GetGetMethod(true).IsStatic ? null : OwnerAs(current, property.DeclaringType, missing, variables, body), property);
            }

            body.Add(finish(read, result));
            body.Add(Expression.Label(done, Expression.Constant(true)));
            Type delegateType = output.IsByRef ? typeof(ExpressionReader<>).MakeGenericType(output.GetElementType()) : typeof(VectorReader);
            return Expression.Lambda(delegateType, Expression.Block(typeof(bool), variables, body), target, result).Compile();
        }

        private static ExpressionReader<T> Compile<T>(MemberInfo member, Func<Expression, Expression> convert, Func<object, T> convertRaw)
        {
            try
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                ParameterExpression output = Expression.Parameter(typeof(T).MakeByRefType(), "value");
                Expression read = Read(owner, member);
                if (read == null)
                {
                    return null;
                }

                BlockExpression body = Expression.Block(typeof(bool), Expression.Assign(output, convert(read)), Expression.Constant(true));
                return Expression.Lambda<ExpressionReader<T>>(body, owner, output).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidProgramException)
            {
                LogFallback(member, exception);
                ReflectedMember<T> reflected = new ReflectedMember<T>(member, convertRaw);
                return reflected.Read;
            }
        }

        private static VectorReader CompileVector(MemberInfo member)
        {
            Type type = TypeOf(member);
            int count = ComponentCount(type);
            try
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                ParameterExpression components = Expression.Parameter(typeof(double[]), "components");
                ParameterExpression vector = Expression.Variable(type, "vector");
                Expression read = Read(owner, member);
                if (read == null)
                {
                    return null;
                }

                List<Expression> body = new List<Expression> { Expression.Assign(vector, read) };
                for (int i = 0; i < count; i++)
                {
                    Expression component = Expression.PropertyOrField(vector, componentNames[i]);
                    body.Add(Expression.Assign(Expression.ArrayAccess(components, Expression.Constant(i)), Expression.Convert(component, typeof(double))));
                }

                body.Add(Expression.Constant(true));
                return Expression.Lambda<VectorReader>(Expression.Block(typeof(bool), new[] { vector }, body), owner, components).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidProgramException)
            {
                LogFallback(member, exception);
                ReflectedMember<object> reflected = new ReflectedMember<object>(member, raw => raw);
                return (object instance, double[] components) =>
                {
                    reflected.Read(instance, out object boxed);
                    for (int i = 0; i < count; i++)
                    {
                        object component = boxed.GetType().GetField(componentNames[i]) != null
                            ? boxed.GetType().GetField(componentNames[i]).GetValue(boxed)
                            : boxed.GetType().GetProperty(componentNames[i]).GetValue(boxed, null);
                        components[i] = Convert.ToDouble(component, CultureInfo.InvariantCulture);
                    }

                    return true;
                };
            }
        }

        private static Expression Read(ParameterExpression owner, MemberInfo member)
        {
            switch (member)
            {
                case FieldInfo field:
                    return Expression.Field(field.IsStatic ? null : Typed(owner, field.DeclaringType), field);
                case PropertyInfo property:
                    return Expression.Property(property.GetGetMethod(true).IsStatic ? null : Typed(owner, property.DeclaringType), property);
                default:
                    return null;
            }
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
                default:
                    return null;
            }
        }

        private static bool IsNumber(Type type)
        {
            return type == typeof(sbyte) || type == typeof(byte) || type == typeof(short) || type == typeof(ushort) || type == typeof(int) || type == typeof(uint) ||
                type == typeof(long) || type == typeof(ulong) || type == typeof(float) || type == typeof(double);
        }

        private static void LogFallback(MemberInfo member, Exception exception)
        {
            FallbackCount++;
            InvokeGuard.LogOnce("accessor-compile:" + ExpressionCompiler.DisplayName(member.DeclaringType) + "." + member.Name,
                $"The reader of {ExpressionCompiler.DisplayName(member.DeclaringType)}.{member.Name} could not be compiled ({exception.GetType().Name}); " +
                "it reads through reflection.");
        }

        private sealed class ReflectedChain
        {
            public readonly ExpressionReader<object> Read;
            private readonly FieldInfo[] chain;

            public ReflectedChain(FieldInfo[] chain)
            {
                this.chain = chain;
                Read = Walk;
            }

            private bool Walk(object target, out object parent)
            {
                object current = target;
                foreach (FieldInfo field in chain)
                {
                    if (!field.IsStatic && !field.DeclaringType.IsInstanceOfType(current))
                    {
                        parent = null;
                        return false;
                    }

                    current = field.GetValue(field.IsStatic ? null : current);
                    if (current == null)
                    {
                        parent = null;
                        return false;
                    }
                }

                parent = current;
                return true;
            }
        }

        private sealed class ReflectedMember<T>
        {
            public readonly ExpressionReader<T> Read;
            private readonly MemberInfo member;
            private readonly Func<object, T> convert;

            public ReflectedMember(MemberInfo member, Func<object, T> convert)
            {
                this.member = member;
                this.convert = convert;
                Read = Get;
            }

            private bool Get(object owner, out T value)
            {
                object raw = member is FieldInfo field ? field.GetValue(field.IsStatic ? null : owner) : (member as PropertyInfo)?.GetValue(owner, null);
                value = convert(raw);
                return true;
            }
        }

        /// <summary>A parent chain and the member read at its end.</summary>
        private readonly struct TargetKey : IEquatable<TargetKey>
        {
            private readonly ChainKey chain;
            private readonly MemberInfo member;
            private readonly bool hasChain;

            public TargetKey(FieldInfo[] chain, MemberInfo member)
            {
                hasChain = chain != null;
                this.chain = new ChainKey(chain ?? Array.Empty<FieldInfo>());
                this.member = member;
            }

            public bool Equals(TargetKey other)
            {
                return hasChain == other.hasChain && member == other.member && chain.Equals(other.chain);
            }

            public override bool Equals(object obj)
            {
                return obj is TargetKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return unchecked(chain.GetHashCode() * 31 + (member != null ? member.GetHashCode() : 0));
            }
        }

        private readonly struct ChainKey : IEquatable<ChainKey>
        {
            private readonly FieldInfo[] chain;
            private readonly int hash;

            public ChainKey(FieldInfo[] chain)
            {
                this.chain = chain;
                int value = 17;
                foreach (FieldInfo field in chain)
                {
                    value = unchecked(value * 31 + field.GetHashCode());
                }

                hash = value;
            }

            public bool Equals(ChainKey other)
            {
                if (other.chain.Length != chain.Length)
                {
                    return false;
                }

                for (int i = 0; i < chain.Length; i++)
                {
                    if (chain[i] != other.chain[i])
                    {
                        return false;
                    }
                }

                return true;
            }

            public override bool Equals(object obj)
            {
                return obj is ChainKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return hash;
            }
        }
    }
}