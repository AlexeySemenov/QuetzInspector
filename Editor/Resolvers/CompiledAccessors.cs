using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using PD.QuetzInspector.Editor.Tree;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>A read along a step sequence from a target object; <paramref name="indices"/> holds one index per element step, in order.</summary>
    internal delegate bool IndexedReader<T>(object target, int[] indices, out T value);

    /// <summary>Fills <paramref name="components"/> (length 4 or more) with a vector's components at the end of a step sequence.</summary>
    internal delegate bool IndexedVectorReader(object target, int[] indices, double[] components);

    /// <summary>
    /// Compiled reads of serialized and reflected members, so Layout runs no FieldInfo/PropertyInfo reflection. A read walks a step sequence
    /// (PathStep: a field, or an element of an array or List&lt;T&gt; whose index the call passes in) from a target object: the chain to a node's
    /// parent (struct steps read boxed copies, as FieldInfo.GetValue does), and typed reads of a node's own value (number, vector components,
    /// Unity object, string, object) that box nothing. Each is compiled once per step sequence for the domain, so every element of a list shares
    /// one compile; an index out of range or a null owner on the way reads as missing. A body that will not compile reads through reflection,
    /// logged once. A member's value on its owner is compiled once per member; property getters are project code: call their readers inside
    /// InvokeGuard.
    /// </summary>
    internal static class CompiledAccessors
    {
        private static readonly IndexedReader<object> identity = Identity;
        private static readonly ExpressionReader<object> unbound = Unbound;
        private static readonly Dictionary<PathShape, IndexedReader<object>> parents = new Dictionary<PathShape, IndexedReader<object>>();
        private static readonly Dictionary<MemberInfo, ExpressionReader<object>> values = new Dictionary<MemberInfo, ExpressionReader<object>>();
        private static readonly Dictionary<PathShape, IndexedReader<double>> numbersAt = new Dictionary<PathShape, IndexedReader<double>>();
        private static readonly Dictionary<PathShape, IndexedReader<Object>> objectsAt = new Dictionary<PathShape, IndexedReader<Object>>();
        private static readonly Dictionary<PathShape, IndexedReader<string>> textsAt = new Dictionary<PathShape, IndexedReader<string>>();
        private static readonly Dictionary<PathShape, IndexedReader<object>> valuesAt = new Dictionary<PathShape, IndexedReader<object>>();
        private static readonly Dictionary<PathShape, IndexedVectorReader> vectorsAt = new Dictionary<PathShape, IndexedVectorReader>();
        private static readonly string[] componentNames = { "x", "y", "z", "w" };

        /// <summary>How many readers would not compile and read through reflection instead.</summary>
        public static int FallbackCount { get; private set; }

        /// <summary>From a target object to the object at the end of <paramref name="steps"/>; false when an owner on the way, or that object, is null.</summary>
        public static IndexedReader<object> Parent(PathStep[] steps)
        {
            if (steps == null || steps.Length == 0)
            {
                return identity;
            }

            PathShape key = new PathShape(steps);
            if (!parents.TryGetValue(key, out IndexedReader<object> reader))
            {
                reader = CompileParent(steps);
                parents.Add(key, reader);
            }

            return reader;
        }

        /// <summary><paramref name="reader"/> with a node's indices bound once, so a call allocates nothing.</summary>
        public static ExpressionReader<object> Bind(IndexedReader<object> reader, int[] indices)
        {
            if (reader == identity)
            {
                return unbound;
            }

            return (object target, out object value) => reader(target, indices, out value);
        }

        /// <summary>A field's or readable property's value on its owner, boxed when it is a value type; a static member ignores the owner.</summary>
        public static ExpressionReader<object> MemberValue(MemberInfo member)
        {
            if (!values.TryGetValue(member, out ExpressionReader<object> reader))
            {
                reader = CompileMember(member);
                values.Add(member, reader);
            }

            return reader;
        }

        /// <summary>A numeric scalar (int, long, the small integers, float, double) at the end of <paramref name="steps"/>, as double; null for another type.</summary>
        public static IndexedReader<double> NumberAt(PathStep[] steps)
        {
            return At(numbersAt, steps, type => IsNumber(type), read => Expression.Convert(read, typeof(double)),
                raw => Convert.ToDouble(raw, CultureInfo.InvariantCulture));
        }

        /// <summary>A UnityEngine.Object at the end of <paramref name="steps"/>, by reference; null for another type.</summary>
        public static IndexedReader<Object> UnityObjectAt(PathStep[] steps)
        {
            return At(objectsAt, steps, type => typeof(Object).IsAssignableFrom(type), read => Expression.Convert(read, typeof(Object)), raw => raw as Object);
        }

        /// <summary>A string at the end of <paramref name="steps"/>; null for another type.</summary>
        public static IndexedReader<string> TextAt(PathStep[] steps)
        {
            return At(textsAt, steps, type => type == typeof(string), read => read, raw => raw as string);
        }

        /// <summary>The value at the end of <paramref name="steps"/> as an object (boxed only when it is a value type); a null value reads as null.</summary>
        public static IndexedReader<object> ValueAt(PathStep[] steps)
        {
            return At(valuesAt, steps, type => true, read => read.Type == typeof(object) ? read : Expression.Convert(read, typeof(object)), raw => raw);
        }

        /// <summary>A Vector2/3/4 or Vector2Int/3Int at the end of <paramref name="steps"/>, its components as doubles, x y z w; null for another type.</summary>
        public static IndexedVectorReader VectorAt(PathStep[] steps)
        {
            if (steps == null || steps.Length == 0)
            {
                return null;
            }

            PathShape key = new PathShape(steps);
            if (vectorsAt.TryGetValue(key, out IndexedVectorReader reader))
            {
                return reader;
            }

            int count = ComponentCount(steps[steps.Length - 1].ValueType);
            if (count == 0)
            {
                vectorsAt.Add(key, null);
                return null;
            }

            try
            {
                ParameterExpression target = Expression.Parameter(typeof(object), "target");
                ParameterExpression indices = Expression.Parameter(typeof(int[]), "indices");
                ParameterExpression components = Expression.Parameter(typeof(double[]), "components");
                LabelTarget done = Expression.Label(typeof(bool), "done");
                Expression missing = Expression.Return(done, Expression.Constant(false));
                List<ParameterExpression> variables = new List<ParameterExpression>();
                List<Expression> body = new List<Expression>();
                Expression read = AppendSteps(target, indices, steps, missing, variables, body, false);
                ParameterExpression vector = Expression.Variable(read.Type, "vector");
                variables.Add(vector);
                body.Add(Expression.Assign(vector, read));
                for (int i = 0; i < count; i++)
                {
                    body.Add(Expression.Assign(Expression.ArrayAccess(components, Expression.Constant(i)),
                        Expression.Convert(Expression.PropertyOrField(vector, componentNames[i]), typeof(double))));
                }

                body.Add(Expression.Label(done, Expression.Constant(true)));
                reader = Expression.Lambda<IndexedVectorReader>(Expression.Block(typeof(bool), variables, body), target, indices, components).Compile();
            }
            catch (Exception exception) when (IsCompileFailure(exception))
            {
                LogFallback(steps[steps.Length - 1], exception);
                ReflectedPath path = new ReflectedPath(steps, false);
                reader = (object target, int[] indices, double[] components) =>
                {
                    if (!path.Read(target, indices, out object boxed) || boxed == null)
                    {
                        return false;
                    }

                    for (int i = 0; i < count; i++)
                    {
                        Type type = boxed.GetType();
                        object component = type.GetField(componentNames[i]) != null
                            ? type.GetField(componentNames[i]).GetValue(boxed)
                            : type.GetProperty(componentNames[i])?.GetValue(boxed, null);
                        components[i] = Convert.ToDouble(component, CultureInfo.InvariantCulture);
                    }

                    return true;
                };
            }

            vectorsAt.Add(key, reader);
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

        private static IndexedReader<T> At<T>(Dictionary<PathShape, IndexedReader<T>> cache, PathStep[] steps, Func<Type, bool> applies,
            Func<Expression, Expression> convert, Func<object, T> convertRaw)
        {
            if (steps == null || steps.Length == 0)
            {
                return null;
            }

            PathShape key = new PathShape(steps);
            if (cache.TryGetValue(key, out IndexedReader<T> reader))
            {
                return reader;
            }

            Type last = steps[steps.Length - 1].ValueType;
            if (last == null || !applies(last))
            {
                cache.Add(key, null);
                return null;
            }

            try
            {
                ParameterExpression target = Expression.Parameter(typeof(object), "target");
                ParameterExpression indices = Expression.Parameter(typeof(int[]), "indices");
                ParameterExpression output = Expression.Parameter(typeof(T).MakeByRefType(), "value");
                LabelTarget done = Expression.Label(typeof(bool), "done");
                Expression missing = Expression.Block(Expression.Assign(output, Expression.Default(typeof(T))), Expression.Return(done, Expression.Constant(false)));
                List<ParameterExpression> variables = new List<ParameterExpression>();
                List<Expression> body = new List<Expression>();
                Expression read = AppendSteps(target, indices, steps, missing, variables, body, false);
                body.Add(Expression.Assign(output, convert(read)));
                body.Add(Expression.Label(done, Expression.Constant(true)));
                reader = Expression.Lambda<IndexedReader<T>>(Expression.Block(typeof(bool), variables, body), target, indices, output).Compile();
            }
            catch (Exception exception) when (IsCompileFailure(exception))
            {
                LogFallback(steps[steps.Length - 1], exception);
                ReflectedPath path = new ReflectedPath(steps, false);
                reader = (object target, int[] indices, out T value) =>
                {
                    bool read = path.Read(target, indices, out object raw);
                    value = read ? convertRaw(raw) : default;
                    return read;
                };
            }

            cache.Add(key, reader);
            return reader;
        }

        private static bool Identity(object target, int[] indices, out object value)
        {
            value = target;
            return true;
        }

        private static bool Unbound(object target, out object value)
        {
            value = target;
            return true;
        }

        private static IndexedReader<object> CompileParent(PathStep[] steps)
        {
            try
            {
                ParameterExpression target = Expression.Parameter(typeof(object), "target");
                ParameterExpression indices = Expression.Parameter(typeof(int[]), "indices");
                ParameterExpression output = Expression.Parameter(typeof(object).MakeByRefType(), "parent");
                LabelTarget done = Expression.Label(typeof(bool), "done");
                Expression missing = Expression.Block(Expression.Assign(output, Expression.Constant(null)), Expression.Return(done, Expression.Constant(false)));
                List<ParameterExpression> variables = new List<ParameterExpression>();
                List<Expression> body = new List<Expression>();
                Expression current = AppendSteps(target, indices, steps, missing, variables, body, true);
                body.Add(Expression.Assign(output, Expression.Convert(current, typeof(object))));
                body.Add(Expression.Label(done, Expression.Constant(true)));
                return Expression.Lambda<IndexedReader<object>>(Expression.Block(typeof(bool), variables, body), target, indices, output).Compile();
            }
            catch (Exception exception) when (IsCompileFailure(exception))
            {
                LogFallback(steps[steps.Length - 1], exception);
                return new ReflectedPath(steps, true).Read;
            }
        }

        /// <summary>
        /// The steps' reads from <paramref name="start"/>; a struct step is copied into a local, never boxed. Every step but the last is
        /// null-checked, and the last one too when <paramref name="checkLast"/> (a parent must exist; a value may be null).
        /// </summary>
        private static Expression AppendSteps(Expression start, ParameterExpression indices, PathStep[] steps, Expression missing, List<ParameterExpression> variables,
            List<Expression> body, bool checkLast)
        {
            Expression current = start;
            int element = 0;
            for (int i = 0; i < steps.Length; i++)
            {
                PathStep step = steps[i];
                ParameterExpression read;
                if (step.IsElement)
                {
                    read = AppendElement(current, indices, element, step, missing, variables, body);
                    element++;
                }
                else
                {
                    FieldInfo field = step.Field;
                    Expression owner = field.IsStatic ? null : OwnerAs(current, field.DeclaringType, missing, variables, body);
                    read = Expression.Variable(field.FieldType);
                    variables.Add(read);
                    body.Add(Expression.Assign(read, Expression.Field(owner, field)));
                }

                if ((i < steps.Length - 1 || checkLast) && !read.Type.IsValueType)
                {
                    body.Add(Expression.IfThen(Expression.ReferenceEqual(read, Expression.Constant(null, read.Type)), missing));
                }

                current = read;
            }

            return current;
        }

        /// <summary>Element <c>indices[position]</c> of the array or List&lt;T&gt; in <paramref name="current"/>; an index out of range is missing.</summary>
        private static ParameterExpression AppendElement(Expression current, ParameterExpression indices, int position, PathStep step, Expression missing,
            List<ParameterExpression> variables, List<Expression> body)
        {
            Type collectionType = step.CollectionType;
            Expression collection = OwnerAs(current, collectionType, missing, variables, body);
            ParameterExpression index = Expression.Variable(typeof(int), "index");
            variables.Add(index);
            body.Add(Expression.Assign(index, Expression.ArrayIndex(indices, Expression.Constant(position))));
            Expression count = collectionType.IsArray ? (Expression)Expression.ArrayLength(collection) : Expression.Property(collection, "Count");
            body.Add(Expression.IfThen(
                Expression.OrElse(Expression.LessThan(index, Expression.Constant(0)), Expression.GreaterThanOrEqual(index, count)), missing));
            ParameterExpression read = Expression.Variable(step.ValueType);
            variables.Add(read);
            Expression item = collectionType.IsArray
                ? (Expression)Expression.ArrayIndex(collection, index)
                : Expression.MakeIndex(collection, collectionType.GetProperty("Item"), new Expression[] { index });
            body.Add(Expression.Assign(read, item));
            return read;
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

        private static ExpressionReader<object> CompileMember(MemberInfo member)
        {
            try
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                ParameterExpression output = Expression.Parameter(typeof(object).MakeByRefType(), "value");
                Expression read = Read(owner, member);
                if (read == null)
                {
                    return null;
                }

                Expression boxed = read.Type == typeof(object) ? read : Expression.Convert(read, typeof(object));
                BlockExpression body = Expression.Block(typeof(bool), Expression.Assign(output, boxed), Expression.Constant(true));
                return Expression.Lambda<ExpressionReader<object>>(body, owner, output).Compile();
            }
            catch (Exception exception) when (IsCompileFailure(exception))
            {
                LogFallback(member, exception);
                return new ReflectedMember(member).Read;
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

        private static bool IsNumber(Type type)
        {
            return type == typeof(sbyte) || type == typeof(byte) || type == typeof(short) || type == typeof(ushort) || type == typeof(int) || type == typeof(uint) ||
                type == typeof(long) || type == typeof(ulong) || type == typeof(float) || type == typeof(double);
        }

        private static bool IsCompileFailure(Exception exception)
        {
            return exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException || exception is MemberAccessException ||
                exception is InvalidProgramException;
        }

        private static void LogFallback(PathStep step, Exception exception)
        {
            if (step.IsElement)
            {
                LogFallback(ExpressionCompiler.DisplayName(step.CollectionType), "element", exception);
                return;
            }

            LogFallback(step.Field, exception);
        }

        private static void LogFallback(MemberInfo member, Exception exception)
        {
            LogFallback(ExpressionCompiler.DisplayName(member.DeclaringType), member.Name, exception);
        }

        private static void LogFallback(string owner, string name, Exception exception)
        {
            FallbackCount++;
            InvokeGuard.LogOnce("accessor-compile:" + owner + "." + name,
                $"The reader of {owner}.{name} could not be compiled ({exception.GetType().Name}); it reads through reflection.");
        }

        /// <summary>A step sequence walked through reflection: FieldInfo.GetValue and the IList indexer.</summary>
        private sealed class ReflectedPath
        {
            public readonly IndexedReader<object> Read;
            private readonly PathStep[] steps;
            private readonly bool checkLast;

            public ReflectedPath(PathStep[] steps, bool checkLast)
            {
                this.steps = steps;
                this.checkLast = checkLast;
                Read = Walk;
            }

            private bool Walk(object target, int[] indices, out object value)
            {
                object current = target;
                int element = 0;
                for (int i = 0; i < steps.Length; i++)
                {
                    PathStep step = steps[i];
                    if (step.IsElement)
                    {
                        int index = element < indices.Length ? indices[element] : -1;
                        element++;
                        if (!(current is IList list) || index < 0 || index >= list.Count)
                        {
                            value = null;
                            return false;
                        }

                        current = list[index];
                    }
                    else
                    {
                        FieldInfo field = step.Field;
                        if (!field.IsStatic && !field.DeclaringType.IsInstanceOfType(current))
                        {
                            value = null;
                            return false;
                        }

                        current = field.GetValue(field.IsStatic ? null : current);
                    }

                    if (current == null && (i < steps.Length - 1 || checkLast))
                    {
                        value = null;
                        return false;
                    }
                }

                value = current;
                return true;
            }
        }

        private sealed class ReflectedMember
        {
            public readonly ExpressionReader<object> Read;
            private readonly MemberInfo member;

            public ReflectedMember(MemberInfo member)
            {
                this.member = member;
                Read = Get;
            }

            private bool Get(object owner, out object value)
            {
                value = member is FieldInfo field ? field.GetValue(field.IsStatic ? null : owner) : (member as PropertyInfo)?.GetValue(owner, null);
                return true;
            }
        }
    }
}