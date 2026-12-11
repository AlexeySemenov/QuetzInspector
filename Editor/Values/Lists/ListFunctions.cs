using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Utilities;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Values.Lists
{
    /// <summary>
    /// A list's project callbacks, bound once per (owner type, name) for the domain on the list's owner object: OnTitleBarGUI, drawn every
    /// event, as a compiled delegate (a method name) or an "@" action; OnBeginListElementGUI and OnEndListElementGUI (void M(int)), run around
    /// every drawn element on every event, and ElementColor (Color M(int), or Color M(int, Color) given the zebra colour), read on Layout, as
    /// compiled delegates; CustomAddFunction, either void (the project adds the element itself, Decisions.md K28) or returning the element
    /// (D9); CustomRemoveElementFunction taking the element (K28). Add and remove run on clicks only and are called through reflection. A name
    /// that does not bind is logged once and the list falls back to its own behaviour.
    /// </summary>
    internal static class ListFunctions
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Dictionary<(Type, string), Action<object>> titleBars = new Dictionary<(Type, string), Action<object>>();
        private static readonly Dictionary<(MemberEntry, string), ActionSlot> titleBarSlots = new Dictionary<(MemberEntry, string), ActionSlot>();
        private static readonly Dictionary<(Type, string), string> titleBarKeys = new Dictionary<(Type, string), string>();
        private static readonly Dictionary<(Type, string), Action<object, int>> elementCallbacks = new Dictionary<(Type, string), Action<object, int>>();
        private static readonly Dictionary<(Type, string), Func<object, int, Color, Color>> elementColors = new Dictionary<(Type, string), Func<object, int, Color, Color>>();
        private static readonly Dictionary<(Type, string), string> callbackKeys = new Dictionary<(Type, string), string>();
        private static readonly GuardedCall guardedCall = new GuardedCall();
        private static readonly GuardedIndexCall guardedIndexCall = new GuardedIndexCall();
        private static readonly GuardedColor guardedColor = new GuardedColor();

        /// <summary>
        /// Runs the list's OnTitleBarGUI on target 0's owner of the list, inside InvokeGuard (a throw is logged once). A struct owner is a
        /// boxed copy written back afterwards. Nothing allocates per call once bound.
        /// </summary>
        public static void DrawTitleBar(QuetzProperty list, string name)
        {
            if (string.IsNullOrEmpty(name) || !PropertyPathWalker.TryGetParent(list, 0, out object owner) || owner == null)
            {
                return;
            }

            Type ownerType = owner.GetType();
            if (name[0] == QuetzExpressionParser.Prefix)
            {
                ActionSlot slot = TitleBarSlot(list, name);
                if (ownerType.IsValueType)
                {
                    PropertyPathWalker.TryInvokeOnParent(list, 0, live => slot.TryInvoke(live, out _));
                }
                else
                {
                    slot.TryInvoke(owner, out _);
                }

                return;
            }

            Action<object> call = TitleBar(ownerType, name, out string key);
            if (call == null)
            {
                return;
            }

            if (ownerType.IsValueType)
            {
                PropertyPathWalker.TryInvokeOnParent(list, 0, live => InvokeGuard.TryRun(() => call(live), key));
                return;
            }

            guardedCall.TryRun(call, owner, key);
        }

        /// <summary>
        /// Runs OnBeginListElementGUI or OnEndListElementGUI (<paramref name="name"/>) for element <paramref name="index"/> on <paramref name="owner"/>,
        /// inside InvokeGuard (a throw is logged once). Nothing allocates per call once bound.
        /// </summary>
        public static void RunElementCallback(object owner, string name, int index)
        {
            if (owner == null || string.IsNullOrEmpty(name))
            {
                return;
            }

            Action<object, int> call = ElementCallback(owner.GetType(), name, out string key);
            if (call != null)
            {
                guardedIndexCall.TryRun(call, owner, index, key);
            }
        }

        /// <summary>The ElementColor (<paramref name="name"/>) of element <paramref name="index"/> on <paramref name="owner"/>; false when it does not bind or throws.</summary>
        public static bool TryElementColor(object owner, string name, int index, Color zebra, out Color color)
        {
            color = zebra;
            if (owner == null || string.IsNullOrEmpty(name))
            {
                return false;
            }

            Func<object, int, Color, Color> read = ElementColor(owner.GetType(), name, out string key);
            return read != null && guardedColor.TryRead(read, owner, index, zebra, key, out color);
        }

        /// <summary>The list's CustomAddFunction on <paramref name="ownerType"/>: a parameterless method; null when the name does not bind.</summary>
        public static MethodInfo AddFunction(Type ownerType, string name)
        {
            MethodInfo method = First(ownerType, name, 0);
            if (method == null && !string.IsNullOrEmpty(name))
            {
                InvokeGuard.LogOnce("list-add:" + TypeNames.Format(ownerType) + "." + name,
                    $"{TypeNames.Format(ownerType)}: the CustomAddFunction \"{name}\" is not a parameterless method; '+' adds a default element instead.");
            }

            return method;
        }

        /// <summary>The list's CustomRemoveElementFunction on <paramref name="ownerType"/>: a method taking the element; null when the name does not bind.</summary>
        public static MethodInfo RemoveFunction(Type ownerType, string name)
        {
            MethodInfo method = First(ownerType, name, 1);
            if (method == null && !string.IsNullOrEmpty(name))
            {
                InvokeGuard.LogOnce("list-remove:" + TypeNames.Format(ownerType) + "." + name,
                    $"{TypeNames.Format(ownerType)}: the CustomRemoveElementFunction \"{name}\" is not a method taking the element; the element is removed instead.");
            }

            return method;
        }

        /// <summary>The type of the list's owner object on target 0, the type its functions are looked up on; null when it cannot be read.</summary>
        public static Type OwnerType(QuetzProperty list)
        {
            return PropertyPathWalker.TryGetParent(list, 0, out object owner) && owner != null ? owner.GetType() : null;
        }

        private static MethodInfo First(Type ownerType, string name, int parameters)
        {
            foreach (MethodInfo method in MemberResolver.FindMethods(ownerType, name))
            {
                if (method.GetParameters().Length == parameters)
                {
                    return method;
                }
            }

            return null;
        }

        private static Action<object> TitleBar(Type ownerType, string name, out string key)
        {
            if (!titleBarKeys.TryGetValue((ownerType, name), out key))
            {
                key = "list-title-bar:" + TypeNames.Format(ownerType) + "." + name;
                titleBarKeys.Add((ownerType, name), key);
            }

            if (titleBars.TryGetValue((ownerType, name), out Action<object> call))
            {
                return call;
            }

            MethodInfo method = First(ownerType, name, 0);
            if (method == null)
            {
                InvokeGuard.LogOnce(key + ":unbound", $"{TypeNames.Format(ownerType)}: the OnTitleBarGUI \"{name}\" is not a parameterless method or an @-expression; nothing is drawn for it.");
            }
            else
            {
                ParameterExpression parameter = Expression.Parameter(typeof(object), "owner");
                Expression body = method.IsStatic ? Expression.Call(method) : Expression.Call(Expression.Convert(parameter, method.DeclaringType), method);
                call = Expression.Lambda<Action<object>>(Expression.Block(typeof(void), body), parameter).Compile();
            }

            titleBars.Add((ownerType, name), call);
            return call;
        }

        private static string CallbackKey(Type ownerType, string name)
        {
            if (!callbackKeys.TryGetValue((ownerType, name), out string key))
            {
                key = "list-callback:" + TypeNames.Format(ownerType) + "." + name;
                callbackKeys.Add((ownerType, name), key);
            }

            return key;
        }

        /// <summary>void M(int) on the owner type, compiled once.</summary>
        private static Action<object, int> ElementCallback(Type ownerType, string name, out string key)
        {
            key = CallbackKey(ownerType, name);
            if (elementCallbacks.TryGetValue((ownerType, name), out Action<object, int> call))
            {
                return call;
            }

            MethodInfo method = null;
            foreach (MethodInfo candidate in MemberResolver.FindMethods(ownerType, name))
            {
                ParameterInfo[] parameters = candidate.GetParameters();
                if (parameters.Length == 1 && parameters[0].ParameterType == typeof(int))
                {
                    method = candidate;
                    break;
                }
            }

            if (method == null)
            {
                InvokeGuard.LogOnce(key + ":unbound", $"{TypeNames.Format(ownerType)}: the list element callback \"{name}\" is not a method taking the element index; nothing is drawn for it.");
            }
            else
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                ParameterExpression index = Expression.Parameter(typeof(int), "index");
                Expression body = method.IsStatic ? Expression.Call(method, index) : Expression.Call(Expression.Convert(owner, method.DeclaringType), method, index);
                call = Expression.Lambda<Action<object, int>>(Expression.Block(typeof(void), body), owner, index).Compile();
            }

            elementCallbacks.Add((ownerType, name), call);
            return call;
        }

        /// <summary>Color M(int) or Color M(int, Color) on the owner type, compiled once into one shape.</summary>
        private static Func<object, int, Color, Color> ElementColor(Type ownerType, string name, out string key)
        {
            key = CallbackKey(ownerType, name);
            if (elementColors.TryGetValue((ownerType, name), out Func<object, int, Color, Color> read))
            {
                return read;
            }

            MethodInfo method = null;
            bool takesColor = false;
            foreach (MethodInfo candidate in MemberResolver.FindMethods(ownerType, name))
            {
                ParameterInfo[] parameters = candidate.GetParameters();
                if (candidate.ReturnType != typeof(Color) || parameters.Length < 1 || parameters.Length > 2 || parameters[0].ParameterType != typeof(int) ||
                    parameters.Length == 2 && parameters[1].ParameterType != typeof(Color))
                {
                    continue;
                }

                method = candidate;
                takesColor = parameters.Length == 2;
                break;
            }

            if (method == null)
            {
                InvokeGuard.LogOnce(key + ":unbound", $"{TypeNames.Format(ownerType)}: the ElementColor \"{name}\" is not a method returning a Color for the element index; the rows keep their zebra colours.");
            }
            else
            {
                ParameterExpression owner = Expression.Parameter(typeof(object), "owner");
                ParameterExpression index = Expression.Parameter(typeof(int), "index");
                ParameterExpression zebra = Expression.Parameter(typeof(Color), "zebra");
                Expression instance = method.IsStatic ? null : Expression.Convert(owner, method.DeclaringType);
                Expression body = takesColor ? Expression.Call(instance, method, index, zebra) : Expression.Call(instance, method, index);
                read = Expression.Lambda<Func<object, int, Color, Color>>(body, owner, index, zebra).Compile();
            }

            elementColors.Add((ownerType, name), read);
            return read;
        }

        private static ActionSlot TitleBarSlot(QuetzProperty list, string text)
        {
            MemberEntry member = list.Member;
            if (!titleBarSlots.TryGetValue((member, text), out ActionSlot slot))
            {
                slot = ActionSlot.Create(text, SlotKeys.Make(member?.Member?.DeclaringType, list.Name, "ListDrawerSettings", "OnTitleBarGUI", text));
                titleBarSlots.Add((member, text), slot);
            }

            return slot;
        }

        /// <summary>An element callback inside InvokeGuard through a delegate made once.</summary>
        private sealed class GuardedIndexCall
        {
            private readonly Action call;
            private Action<object, int> target;
            private object operand;
            private int index;

            public GuardedIndexCall()
            {
                call = Call;
            }

            public void TryRun(Action<object, int> function, object owner, int element, string key)
            {
                Action<object, int> previousTarget = target;
                object previousOperand = operand;
                int previousIndex = index;
                target = function;
                operand = owner;
                index = element;
                try
                {
                    InvokeGuard.TryRun(call, key);
                }
                finally
                {
                    target = previousTarget;
                    operand = previousOperand;
                    index = previousIndex;
                }
            }

            private void Call()
            {
                target(operand, index);
            }
        }

        /// <summary>An ElementColor read inside InvokeGuard through a delegate made once.</summary>
        private sealed class GuardedColor
        {
            private readonly Func<Color> call;
            private Func<object, int, Color, Color> target;
            private object operand;
            private int index;
            private Color zebra;

            public GuardedColor()
            {
                call = Call;
            }

            public bool TryRead(Func<object, int, Color, Color> function, object owner, int element, Color fallback, string key, out Color color)
            {
                target = function;
                operand = owner;
                index = element;
                zebra = fallback;
                bool ran = InvokeGuard.TryGet(call, key, out color);
                target = null;
                operand = null;
                return ran;
            }

            private Color Call()
            {
                return target(operand, index, zebra);
            }
        }

        /// <summary>A compiled call inside InvokeGuard through a delegate made once, so a draw allocates no closure.</summary>
        private sealed class GuardedCall
        {
            private readonly Action call;
            private Action<object> target;
            private object operand;

            public GuardedCall()
            {
                call = Call;
            }

            public void TryRun(Action<object> function, object owner, string key)
            {
                Action<object> previousTarget = target;
                object previousOperand = operand;
                target = function;
                operand = owner;
                try
                {
                    InvokeGuard.TryRun(call, key);
                }
                finally
                {
                    target = previousTarget;
                    operand = previousOperand;
                }
            }

            private void Call()
            {
                target(operand);
            }
        }
    }
}