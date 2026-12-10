using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using PD.QuetzInspector.Editor.Utilities;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>A compiled $member or @expression for one context type. False: a null owner on the path. Project code: run it inside InvokeGuard.</summary>
    internal delegate bool ExpressionReader<T>(object context, out T value);

    /// <summary>The binding of one text on one context type: a reader, or the text of the fault (built once).</summary>
    internal sealed class CompiledExpression<T>
    {
        /// <summary>Null when <see cref="Error"/> is set.</summary>
        public readonly ExpressionReader<T> Read;

        /// <summary>Why the text does not bind, such as "no field, property or method 'Foo' on Bar"; null when it binds.</summary>
        public readonly string Error;

        /// <summary>The expression's type before its conversion to T; null when it does not bind.</summary>
        public readonly Type DeclaredType;

        public CompiledExpression(ExpressionReader<T> read, string error, Type declaredType)
        {
            Read = read;
            Error = error;
            DeclaredType = declaredType;
        }
    }

    /// <summary>
    /// Binds $member and @expression texts (the grammar of <see cref="QuetzExpressionParser"/>) on a context type and compiles each binding
    /// once with System.Linq.Expressions (Spikes.md, I1), so evaluation runs no reflection. Texts are parsed once; bindings are cached per
    /// (context type, text, result kind) for the domain. A body that will not compile runs through a reflection interpreter, logged once.
    /// Binding (Decisions.md, K18): segment 0 is a field or property of the context type or a base type (any access, static or instance), a
    /// parameterless method when it is the called last segment, a nested type of the context type or its declaring types, or the longest
    /// dotted prefix naming a loaded type; later segments are members of the previous segment's declared type (on an interface also of the
    /// interfaces it extends and of object, as in C#), static only after a type. A struct field on the path is used in place, as C# uses it,
    /// so a call through it changes the field. A null owner on the path makes the reader return false; it never throws for it.
    /// </summary>
    internal static class ExpressionCompiler
    {
        private const BindingFlags Declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic;

        private static readonly Dictionary<string, QuetzExpressionParseResult> parses = new Dictionary<string, QuetzExpressionParseResult>(StringComparer.Ordinal);
        private static readonly Dictionary<ConditionKey, CompiledExpression<bool>> conditions = new Dictionary<ConditionKey, CompiledExpression<bool>>();
        private static readonly Dictionary<(Type, string), CompiledExpression<object>> values = new Dictionary<(Type, string), CompiledExpression<object>>();
        private static readonly Dictionary<(Type, string), CompiledExpression<double>> numbers = new Dictionary<(Type, string), CompiledExpression<double>>();
        private static readonly Dictionary<(Type, string), CompiledExpression<object>> members = new Dictionary<(Type, string), CompiledExpression<object>>();
        private static readonly Dictionary<(Type, string), CompiledExpression<object>> actions = new Dictionary<(Type, string), CompiledExpression<object>>();

        private static readonly MethodInfo isTrue = typeof(Truthiness).GetMethod(nameof(Truthiness.IsTrue), new[] { typeof(object), typeof(bool), typeof(object) });
        private static readonly MethodInfo isNullOrEmpty = typeof(string).GetMethod(nameof(string.IsNullOrEmpty), new[] { typeof(string) });
        private static readonly MethodInfo unityEquality = typeof(Object).GetMethod("op_Equality", new[] { typeof(Object), typeof(Object) });
        private static readonly MethodInfo unityInequality = typeof(Object).GetMethod("op_Inequality", new[] { typeof(Object), typeof(Object) });

        /// <summary>How many bodies would not compile and run through the reflection interpreter instead.</summary>
        public static int FallbackCount { get; private set; }

        /// <summary>A condition, a member name or "@expression", with the truthiness of Decisions.md Q04 compiled in.</summary>
        public static CompiledExpression<bool> Condition(Type context, string text, bool hasCompareValue, object compareValue)
        {
            ConditionKey key = new ConditionKey(context, text, hasCompareValue, compareValue);
            if (!conditions.TryGetValue(key, out CompiledExpression<bool> compiled))
            {
                compiled = Build(context, text, BindForm.MemberOrExpression, new ConditionResult(hasCompareValue, compareValue));
                conditions.Add(key, compiled);
            }

            return compiled;
        }

        /// <summary>A message, label or other text source: "@expression" or "$member".</summary>
        public static CompiledExpression<object> Value(Type context, string text)
        {
            if (!values.TryGetValue((context, text), out CompiledExpression<object> compiled))
            {
                compiled = Build(context, text, BindForm.DollarOrExpression, ValueResult.Instance);
                values.Add((context, text), compiled);
            }

            return compiled;
        }

        /// <summary>A bound: "@expression" or a bare member name whose value is a number, converted to double.</summary>
        public static CompiledExpression<double> Number(Type context, string text)
        {
            if (!numbers.TryGetValue((context, text), out CompiledExpression<double> compiled))
            {
                compiled = Build(context, text, BindForm.MemberOrExpression, NumberResult.Instance);
                numbers.Add((context, text), compiled);
            }

            return compiled;
        }

        /// <summary>A bare member name (a field, a readable property or a parameterless non-void method), read as an object.</summary>
        public static CompiledExpression<object> Member(Type context, string name)
        {
            if (!members.TryGetValue((context, name), out CompiledExpression<object> compiled))
            {
                compiled = Build(context, name, BindForm.Member, ValueResult.Instance);
                members.Add((context, name), compiled);
            }

            return compiled;
        }

        /// <summary>An "@expression" run for its side effect (OnValueChanged): a parameterless call may return nothing.</summary>
        public static CompiledExpression<object> Action(Type context, string text)
        {
            if (!actions.TryGetValue((context, text), out CompiledExpression<object> compiled))
            {
                compiled = Build(context, text, BindForm.Action, ActionResult.Instance);
                actions.Add((context, text), compiled);
            }

            return compiled;
        }

        /// <summary>A short type name for fault texts: nested types with their declaring types, no namespace.</summary>
        public static string DisplayName(Type type)
        {
            if (type == null)
            {
                return "?";
            }

            string full = TypeNames.Format(type);
            string space = type.Namespace;
            return !string.IsNullOrEmpty(space) && full.StartsWith(space + ".", StringComparison.Ordinal) ? full.Substring(space.Length + 1) : full;
        }

        private static CompiledExpression<T> Build<T>(Type context, string text, BindForm form, Result<T> result)
        {
            if (context == null)
            {
                return new CompiledExpression<T>(null, "no owner object", null);
            }

            Bound root = Bind(context, text ?? string.Empty, form, out string error);
            if (root == null)
            {
                return new CompiledExpression<T>(null, error, null);
            }

            error = result.Check(root.Type, text);
            if (error != null)
            {
                return new CompiledExpression<T>(null, error, root.Type);
            }

            return new CompiledExpression<T>(Compile(context, text, root, result), null, root.Type);
        }

        private static Bound Bind(Type context, string text, BindForm form, out string error)
        {
            error = null;
            if (text.Length > 0 && text[0] == QuetzExpressionParser.Prefix)
            {
                if (form == BindForm.Member)
                {
                    error = "a member name is expected, not an @-expression";
                    return null;
                }

                if (!parses.TryGetValue(text, out QuetzExpressionParseResult parsed))
                {
                    parsed = QuetzExpressionParser.Parse(text);
                    parses.Add(text, parsed);
                }

                if (!parsed.Succeeded)
                {
                    error = $"at character {(parsed.ErrorPosition + 1).ToString(CultureInfo.InvariantCulture)}: {parsed.Error}";
                    return null;
                }

                return BindSyntax(context, parsed.Syntax, form == BindForm.Action, out error);
            }

            string name = text;
            if (form == BindForm.DollarOrExpression)
            {
                if (text.Length == 0 || text[0] != '$')
                {
                    error = "a text resolved at edit time starts with '$' or '@'";
                    return null;
                }

                name = text.Substring(1);
                if (!QuetzExpressionParser.IsIdentifier(name))
                {
                    error = "a $-text names exactly one field, property or method";
                    return null;
                }
            }
            else if (form == BindForm.Action)
            {
                error = "an action text is a method name or an @-expression";
                return null;
            }
            else if (text.Length > 0 && text[0] == '$')
            {
                error = "a member name or an @-expression is expected, not a $-text";
                return null;
            }

            return BindMember(context, name, out error);
        }

        private static Bound BindMember(Type context, string name, out string error)
        {
            error = null;
            if (!MemberResolver.TryFindValue(context, name, out ResolvedMember member))
            {
                error = $"no field, property or method '{name}' on {DisplayName(context)}";
                return null;
            }

            BoundStep step = Step(member.Member);
            return new BoundPath { Steps = new[] { step }, Type = step.Type };
        }

        private static Bound BindSyntax(Type context, QuetzExpressionSyntax syntax, bool allowVoid, out string error)
        {
            switch (syntax.Kind)
            {
                case QuetzExpressionKind.Negation:
                    Bound operand = BindSyntax(context, syntax.Operand, false, out error);
                    if (operand == null)
                    {
                        return null;
                    }

                    if (operand.Type != typeof(bool))
                    {
                        error = $"'!' needs a bool, and {syntax.Operand} is {DisplayName(operand.Type)}";
                        return null;
                    }

                    return new BoundNot { Operand = operand, Type = typeof(bool) };
                case QuetzExpressionKind.IsNullOrEmpty:
                    BoundPath text = BindPath(context, syntax.Path, false, false, out error);
                    if (text == null)
                    {
                        return null;
                    }

                    if (text.Type != typeof(string))
                    {
                        error = $"string.IsNullOrEmpty needs a string, and {Join(syntax.Path)} is {DisplayName(text.Type)}";
                        return null;
                    }

                    return new BoundIsNullOrEmpty { Operand = text, Type = typeof(bool) };
                case QuetzExpressionKind.Call:
                    return BindPath(context, syntax.Path, true, allowVoid, out error);
                default:
                    return BindPath(context, syntax.Path, false, false, out error);
            }
        }

        private static BoundPath BindPath(Type context, IReadOnlyList<string> path, bool lastIsCall, bool allowVoid, out string error)
        {
            error = null;
            List<BoundStep> steps = new List<BoundStep>();
            Type staticOwner = null;
            Type current = context;
            bool currentIsType = false;
            int index = 0;
            bool firstCalled = lastIsCall && path.Count == 1;
            MemberInfo first = firstCalled ? FindCallable(context, path[0]) : FindReadable(context, path[0]);
            if (first != null)
            {
                BoundStep step = Step(first);
                steps.Add(step);
                current = step.Type;
                index = 1;
            }
            else if (!firstCalled)
            {
                Type nested = FindNestedType(context, path[0]);
                if (nested != null)
                {
                    staticOwner = nested;
                    current = nested;
                    currentIsType = true;
                    index = 1;
                }
                else
                {
                    for (int length = path.Count - 1; length >= 1; length--)
                    {
                        Type type = TypeNameIndex.Find(Join(path, length));
                        if (type != null)
                        {
                            staticOwner = type;
                            current = type;
                            currentIsType = true;
                            index = length;
                            break;
                        }
                    }
                }
            }

            if (index == 0)
            {
                error = firstCalled ? $"no parameterless method '{path[0]}' on {DisplayName(context)}" : $"no field, property or method '{path[0]}' on {DisplayName(context)}";
                return null;
            }

            for (; index < path.Count; index++)
            {
                string segment = path[index];
                bool called = lastIsCall && index == path.Count - 1;
                MemberInfo next = called ? FindCallable(current, segment) : FindReadable(current, segment);
                if (next == null && currentIsType && !called)
                {
                    Type nested = FindNestedType(current, segment);
                    if (nested != null)
                    {
                        staticOwner = nested;
                        current = nested;
                        continue;
                    }
                }

                if (next == null)
                {
                    error = called ? $"no parameterless method '{segment}' on {DisplayName(current)}" : $"no field or property '{segment}' on {DisplayName(current)}";
                    return null;
                }

                BoundStep step = Step(next);
                if (currentIsType && !step.IsStatic)
                {
                    error = $"'{segment}' is an instance member, and {DisplayName(current)} is a type";
                    return null;
                }

                steps.Add(step);
                current = step.Type;
                currentIsType = false;
            }

            if (currentIsType)
            {
                error = $"{DisplayName(current)} is a type, not a value";
                return null;
            }

            if (current == typeof(void) && !allowVoid)
            {
                error = $"'{Join(path)}()' returns nothing";
                return null;
            }

            return new BoundPath { StaticOwner = staticOwner, Steps = steps.ToArray(), Type = current };
        }

        private static MemberInfo FindReadable(Type type, string name)
        {
            foreach (Type current in MemberResolver.SearchOrder(type))
            {
                FieldInfo field = current.GetField(name, Declared);
                if (field != null)
                {
                    return field;
                }

                foreach (PropertyInfo property in current.GetProperties(Declared))
                {
                    if (property.Name == name && property.GetIndexParameters().Length == 0 && property.GetGetMethod(true) != null)
                    {
                        return property;
                    }
                }
            }

            return null;
        }

        private static MemberInfo FindCallable(Type type, string name)
        {
            foreach (MethodInfo method in MemberResolver.FindMethods(type, name))
            {
                if (method.GetParameters().Length == 0)
                {
                    return method;
                }
            }

            return null;
        }

        private static Type FindNestedType(Type type, string name)
        {
            for (Type declaring = type; declaring != null; declaring = declaring.DeclaringType)
            {
                for (Type current = declaring; current != null; current = current.BaseType)
                {
                    Type nested = current.GetNestedType(name, BindingFlags.Public | BindingFlags.NonPublic);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
            }

            return null;
        }

        private static BoundStep Step(MemberInfo member)
        {
            switch (member)
            {
                case FieldInfo field:
                    return new BoundStep { Member = field, IsStatic = field.IsStatic, Type = field.FieldType };
                case PropertyInfo property:
                    return new BoundStep { Member = property, IsStatic = property.GetGetMethod(true).IsStatic, Type = property.PropertyType };
                default:
                    MethodInfo method = (MethodInfo)member;
                    return new BoundStep { Member = method, IsStatic = method.IsStatic, Type = method.ReturnType };
            }
        }

        private static string Join(IReadOnlyList<string> path, int count = -1)
        {
            int length = count < 0 ? path.Count : count;
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < length; i++)
            {
                if (i > 0)
                {
                    builder.Append('.');
                }

                builder.Append(path[i]);
            }

            return builder.ToString();
        }

        private static ExpressionReader<T> Compile<T>(Type context, string text, Bound root, Result<T> result)
        {
            try
            {
                ParameterExpression contextParameter = Expression.Parameter(typeof(object), "context");
                ParameterExpression output = Expression.Parameter(typeof(T).MakeByRefType(), "value");
                LabelTarget done = Expression.Label(typeof(bool), "done");
                Emitter emitter = new Emitter(contextParameter, context, output, done, typeof(T));
                Expression value = emitter.Emit(root);
                emitter.Body.Add(Expression.Assign(output, result.Finish(value)));
                emitter.Body.Add(Expression.Label(done, Expression.Constant(true)));
                BlockExpression body = Expression.Block(typeof(bool), emitter.Variables, emitter.Body);
                return Expression.Lambda<ExpressionReader<T>>(body, contextParameter, output).Compile();
            }
            catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is NotSupportedException ||
                exception is MemberAccessException || exception is InvalidProgramException)
            {
                FallbackCount++;
                InvokeGuard.LogOnce("compile:" + DisplayName(context) + ":" + text,
                    $"\"{text}\" on {DisplayName(context)} could not be compiled ({exception.GetType().Name}: {exception.Message}); it runs through reflection.");
                Interpreter<T> interpreter = new Interpreter<T>(root, result);
                return interpreter.Read;
            }
        }

        private enum BindForm
        {
            MemberOrExpression,
            DollarOrExpression,
            Member,
            Action
        }

        private abstract class Bound
        {
            public Type Type;
        }

        private sealed class BoundStep
        {
            public MemberInfo Member;
            public bool IsStatic;
            public Type Type;
        }

        private sealed class BoundPath : Bound
        {
            public Type StaticOwner;
            public BoundStep[] Steps;
        }

        private sealed class BoundNot : Bound
        {
            public Bound Operand;
        }

        private sealed class BoundIsNullOrEmpty : Bound
        {
            public BoundPath Operand;
        }

        /// <summary>
        /// Builds the body: one variable per intermediate reference or copied struct, a null check before each instance step on a reference,
        /// an early "missing" return. A struct field on the path is not copied (see <see cref="EmitPath"/>).
        /// </summary>
        private sealed class Emitter
        {
            public readonly List<ParameterExpression> Variables = new List<ParameterExpression>();
            public readonly List<Expression> Body = new List<Expression>();

            private readonly ParameterExpression context;
            private readonly Type contextType;
            private readonly Expression missing;
            private Expression typedContext;

            public Emitter(ParameterExpression context, Type contextType, ParameterExpression output, LabelTarget done, Type outputType)
            {
                this.context = context;
                this.contextType = contextType;
                missing = Expression.Block(Expression.Assign(output, Expression.Default(outputType)), Expression.Return(done, Expression.Constant(false)));
            }

            public Expression Emit(Bound node)
            {
                switch (node)
                {
                    case BoundNot not:
                        return Expression.Not(Emit(not.Operand));
                    case BoundIsNullOrEmpty empty:
                        return Expression.Call(isNullOrEmpty, Emit(empty.Operand));
                    default:
                        return EmitPath((BoundPath)node);
                }
            }

            private Expression EmitPath(BoundPath path)
            {
                Expression current = path.StaticOwner == null ? TypedContext() : null;
                for (int i = 0; i < path.Steps.Length; i++)
                {
                    BoundStep step = path.Steps[i];
                    Expression owner = null;
                    if (!step.IsStatic)
                    {
                        if (i > 0)
                        {
                            Guard(current);
                        }

                        owner = Adapt(current, step.Member.DeclaringType);
                    }

                    Expression read;
                    switch (step.Member)
                    {
                        case FieldInfo field:
                            read = Expression.Field(owner, field);
                            break;
                        case PropertyInfo property:
                            read = Expression.Property(owner, property);
                            break;
                        default:
                            read = Expression.Call(owner, (MethodInfo)step.Member);
                            break;
                    }

                    if (i == path.Steps.Length - 1 || read.Type == typeof(void))
                    {
                        current = read;
                        continue;
                    }

                    if (step.Member is FieldInfo && read.Type.IsValueType)
                    {
                        // A struct field stays a field access, so LambdaCompiler takes its address as C# does: a call on it, or on a struct
                        // field inside it, changes the field in place (a readonly field is copied first, as in C#). It needs no null check.
                        current = read;
                        continue;
                    }

                    ParameterExpression variable = Expression.Variable(read.Type);
                    Variables.Add(variable);
                    Body.Add(Expression.Assign(variable, read));
                    current = variable;
                }

                return current;
            }

            // A struct context is used through Unbox, so a call on it changes the boxed parent the caller writes back.
            private Expression TypedContext()
            {
                if (contextType.IsValueType)
                {
                    return Expression.Unbox(context, contextType);
                }

                if (typedContext == null)
                {
                    ParameterExpression variable = Expression.Variable(contextType, "owner");
                    Variables.Add(variable);
                    Body.Add(Expression.Assign(variable, Expression.Convert(context, contextType)));
                    typedContext = variable;
                }

                return typedContext;
            }

            private void Guard(Expression owner)
            {
                if (owner.Type.IsValueType)
                {
                    return;
                }

                Expression isNull = typeof(Object).IsAssignableFrom(owner.Type)
                    ? Expression.Equal(Expression.Convert(owner, typeof(Object)), Expression.Constant(null, typeof(Object)), false, unityEquality)
                    : (Expression)Expression.ReferenceEqual(owner, Expression.Constant(null, owner.Type));
                Body.Add(Expression.IfThen(isNull, missing));
            }

            private static Expression Adapt(Expression owner, Type declaringType)
            {
                return declaringType == null || declaringType.IsAssignableFrom(owner.Type) ? owner : Expression.Convert(owner, declaringType);
            }
        }

        /// <summary>
        /// The reflection twin of a compiled body, for a body that would not compile: same binding, same results. Reflection reads a struct
        /// field as a copy, so after a call on such a copy (a method or a property getter) the copies are written back up the chain of struct
        /// fields, as the compiled body changes the fields in place; a readonly field is not written, as in C#.
        /// </summary>
        private sealed class Interpreter<T>
        {
            public readonly ExpressionReader<T> Read;

            private readonly Bound root;
            private readonly Result<T> result;

            public Interpreter(Bound root, Result<T> result)
            {
                this.root = root;
                this.result = result;
                Read = Evaluate;
            }

            private bool Evaluate(object context, out T value)
            {
                if (!TryEvaluate(root, context, out object raw))
                {
                    value = default;
                    return false;
                }

                value = result.Convert(raw);
                return true;
            }

            private static bool TryEvaluate(Bound node, object context, out object value)
            {
                switch (node)
                {
                    case BoundNot not:
                        bool ok = TryEvaluate(not.Operand, context, out object operand);
                        value = ok && !(bool)operand;
                        return ok;
                    case BoundIsNullOrEmpty empty:
                        bool found = TryEvaluate(empty.Operand, context, out object text);
                        value = found && string.IsNullOrEmpty(text as string);
                        return found;
                    default:
                        BoundPath path = (BoundPath)node;
                        BoundStep[] steps = path.Steps;
                        object current = path.StaticOwner == null ? context : null;
                        object[] owners = CopiesStructFields(steps) ? new object[steps.Length] : null;
                        for (int i = 0; i < steps.Length; i++)
                        {
                            BoundStep step = steps[i];
                            if (!step.IsStatic && i > 0 && (current == null || (current is Object unityObject && unityObject == null)))
                            {
                                value = null;
                                return false;
                            }

                            object owner = step.IsStatic ? null : current;
                            if (owners != null)
                            {
                                owners[i] = owner;
                            }

                            switch (step.Member)
                            {
                                case FieldInfo field:
                                    current = field.GetValue(owner);
                                    break;
                                case PropertyInfo property:
                                    current = property.GetValue(owner, null);
                                    WriteBack(steps, owners, i);
                                    break;
                                default:
                                    current = ((MethodInfo)step.Member).Invoke(owner, Array.Empty<object>());
                                    WriteBack(steps, owners, i);
                                    break;
                            }
                        }

                        value = current;
                        return true;
                }
            }

            /// <summary>Whether a step runs on a struct field read before it, a copy that a call may change.</summary>
            private static bool CopiesStructFields(BoundStep[] steps)
            {
                for (int i = 0; i < steps.Length - 1; i++)
                {
                    if (InPlace(steps[i]) && !steps[i + 1].IsStatic)
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>After the call of step <paramref name="call"/>: each struct field copy it ran on is written into the owner it came from.</summary>
            private static void WriteBack(BoundStep[] steps, object[] owners, int call)
            {
                if (owners == null || steps[call].IsStatic)
                {
                    return;
                }

                // owners[j + 1] is the copy step j read and step j + 1 ran on.
                for (int j = call - 1; j >= 0 && !steps[j + 1].IsStatic && InPlace(steps[j]); j--)
                {
                    ((FieldInfo)steps[j].Member).SetValue(steps[j].IsStatic ? null : owners[j], owners[j + 1]);
                }
            }

            /// <summary>A struct field the compiled body uses in place: not readonly, as LambdaCompiler copies a readonly field.</summary>
            private static bool InPlace(BoundStep step)
            {
                return step.Member is FieldInfo field && field.FieldType.IsValueType && !field.IsInitOnly && !field.IsLiteral;
            }
        }

        /// <summary>What the expression's value becomes: the type check at bind time, the compiled conversion and its reflection twin.</summary>
        private abstract class Result<T>
        {
            /// <summary>Null when a value of <paramref name="type"/> converts; otherwise the bind error.</summary>
            public abstract string Check(Type type, string text);

            public abstract Expression Finish(Expression value);

            public abstract T Convert(object value);
        }

        private sealed class ConditionResult : Result<bool>
        {
            private readonly bool hasCompareValue;
            private readonly object compareValue;

            public ConditionResult(bool hasCompareValue, object compareValue)
            {
                this.hasCompareValue = hasCompareValue;
                this.compareValue = compareValue;
            }

            public override string Check(Type type, string text)
            {
                return type == typeof(void) ? "a condition needs a value" : null;
            }

            /// <summary>Decisions.md Q04 without boxing where the declared type decides it; any other case calls Truthiness itself.</summary>
            public override Expression Finish(Expression value)
            {
                Type type = value.Type;
                if (type == typeof(bool))
                {
                    return value;
                }

                if (hasCompareValue)
                {
                    if ((type.IsEnum || IsIntegral(type)) && compareValue != null && (compareValue is Enum || IsIntegral(compareValue.GetType())))
                    {
                        return Expression.Equal(ToInt64(value), Expression.Constant(ToInt64(compareValue)));
                    }

                    return Expression.Call(isTrue, Expression.Convert(value, typeof(object)), Expression.Constant(true), Expression.Constant(compareValue, typeof(object)));
                }

                if (type == typeof(string))
                {
                    // One read of the value: a member or call on the path runs once per evaluation.
                    return Expression.Not(Expression.Call(isNullOrEmpty, value));
                }

                if (typeof(Object).IsAssignableFrom(type))
                {
                    return Expression.NotEqual(Expression.Convert(value, typeof(Object)), Expression.Constant(null, typeof(Object)), false, unityInequality);
                }

                if (type.IsValueType && Nullable.GetUnderlyingType(type) == null)
                {
                    // An enum or any other value is true (Q04); the value is still read, as a call may have side effects.
                    return Expression.Block(value, Expression.Constant(true));
                }

                return Expression.Call(isTrue, Expression.Convert(value, typeof(object)), Expression.Constant(false), Expression.Constant(null, typeof(object)));
            }

            public override bool Convert(object value)
            {
                return Truthiness.IsTrue(value, hasCompareValue, compareValue);
            }

            private static bool IsIntegral(Type type)
            {
                return type == typeof(sbyte) || type == typeof(byte) || type == typeof(short) || type == typeof(ushort) || type == typeof(int) ||
                    type == typeof(uint) || type == typeof(long) || type == typeof(ulong);
            }

            private static Expression ToInt64(Expression value)
            {
                Expression integral = value.Type.IsEnum ? Expression.Convert(value, Enum.GetUnderlyingType(value.Type)) : value;
                return integral.Type == typeof(long) ? integral : Expression.Convert(integral, typeof(long));
            }

            private static long ToInt64(object value)
            {
                if (value is ulong unsigned)
                {
                    return unchecked((long)unsigned);
                }

                if (value is Enum)
                {
                    Type underlying = Enum.GetUnderlyingType(value.GetType());
                    return underlying == typeof(ulong) ? unchecked((long)System.Convert.ToUInt64(value, CultureInfo.InvariantCulture))
                        : System.Convert.ToInt64(value, CultureInfo.InvariantCulture);
                }

                return System.Convert.ToInt64(value, CultureInfo.InvariantCulture);
            }
        }

        private sealed class ValueResult : Result<object>
        {
            public static readonly ValueResult Instance = new ValueResult();

            public override string Check(Type type, string text)
            {
                return type == typeof(void) ? "the text needs a value" : null;
            }

            public override Expression Finish(Expression value)
            {
                return value.Type == typeof(object) ? value : Expression.Convert(value, typeof(object));
            }

            public override object Convert(object value)
            {
                return value;
            }
        }

        private sealed class NumberResult : Result<double>
        {
            public static readonly NumberResult Instance = new NumberResult();

            public override string Check(Type type, string text)
            {
                return IsNumber(type) ? null : $"{text} is {DisplayName(type)}, not a number";
            }

            public override Expression Finish(Expression value)
            {
                return value.Type == typeof(double) ? value : Expression.Convert(value, typeof(double));
            }

            public override double Convert(object value)
            {
                return System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }

            private static bool IsNumber(Type type)
            {
                return type == typeof(sbyte) || type == typeof(byte) || type == typeof(short) || type == typeof(ushort) || type == typeof(int) ||
                    type == typeof(uint) || type == typeof(long) || type == typeof(ulong) || type == typeof(float) || type == typeof(double) ||
                    type == typeof(decimal);
            }
        }

        private sealed class ActionResult : Result<object>
        {
            public static readonly ActionResult Instance = new ActionResult();

            public override string Check(Type type, string text)
            {
                return null;
            }

            public override Expression Finish(Expression value)
            {
                return Expression.Block(value, Expression.Constant(null, typeof(object)));
            }

            public override object Convert(object value)
            {
                return null;
            }
        }

        private readonly struct ConditionKey : IEquatable<ConditionKey>
        {
            private readonly Type context;
            private readonly string text;
            private readonly bool hasCompareValue;
            private readonly object compareValue;

            public ConditionKey(Type context, string text, bool hasCompareValue, object compareValue)
            {
                this.context = context;
                this.text = text;
                this.hasCompareValue = hasCompareValue;
                this.compareValue = compareValue;
            }

            public bool Equals(ConditionKey other)
            {
                return context == other.context && string.Equals(text, other.text, StringComparison.Ordinal) && hasCompareValue == other.hasCompareValue &&
                    Equals(compareValue, other.compareValue) && (compareValue == null || compareValue.GetType() == other.compareValue.GetType());
            }

            public override bool Equals(object obj)
            {
                return obj is ConditionKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = context != null ? context.GetHashCode() : 0;
                    hash = hash * 31 + (text != null ? StringComparer.Ordinal.GetHashCode(text) : 0);
                    hash = hash * 31 + (hasCompareValue ? 1 : 0);
                    return hash * 31 + (compareValue != null ? compareValue.GetHashCode() : 0);
                }
            }
        }
    }
}