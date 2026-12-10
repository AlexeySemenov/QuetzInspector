using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Resolvers
{
    /// <summary>
    /// Runs project code (getters, conditions, callbacks, drawers) so that a failure becomes a fault and one log line per key, never
    /// an exception in drawing code. ExitGUIException always passes through, also when reflection wrapped it in a
    /// TargetInvocationException: Unity uses it to end a GUI event, and unwraps it the same way.
    /// </summary>
    internal static class InvokeGuard
    {
        private static readonly HashSet<string> logged = new HashSet<string>();

        public static bool TryRun(Action action, string key)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception exception) when (!IsExitGui(exception))
            {
                LogErrorOnce(key, Describe(exception) + " (" + key + ")");
                return false;
            }
        }

        public static bool TryGet<T>(Func<T> getter, string key, out T value)
        {
            try
            {
                value = getter();
                return true;
            }
            catch (Exception exception) when (!IsExitGui(exception))
            {
                LogErrorOnce(key, Describe(exception) + " (" + key + ")");
                value = default;
                return false;
            }
        }

        /// <summary>
        /// Runs project code that a user action triggered once (a setter, an OnValueChanged handler): unlike per-frame code, its failure
        /// is logged every time, so each change that fails says so.
        /// </summary>
        public static bool TryRunReported(Action action, string context)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception exception) when (!IsExitGui(exception))
            {
                Debug.LogError("[Quetz] " + context + ": " + Describe(exception));
                return false;
            }
        }

        /// <summary>
        /// Runs project code a click triggered, outside any GUI event (a button from EditorApplication.delayCall). A failure is logged
        /// every time. An ExitGUIException ends the call like a return: there is no GUI event to end, and letting it out would cut off
        /// the other delayCall subscribers.
        /// </summary>
        public static bool TryRunOutsideGui(Action action, string context)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception exception) when (IsExitGui(exception))
            {
                return true;
            }
            catch (Exception exception)
            {
                Debug.LogError("[Quetz] " + context + ": " + Describe(exception));
                return false;
            }
        }

        /// <summary>Whether <paramref name="exception"/> is an ExitGUIException, also inside the TargetInvocationExceptions of reflection calls.</summary>
        public static bool IsExitGui(Exception exception)
        {
            return Unwrap(exception) is ExitGUIException;
        }

        /// <summary>A note about something Quetz does not do yet or cannot resolve, logged once per key per domain.</summary>
        public static void LogOnce(string key, string message)
        {
            if (logged.Add(key))
            {
                Debug.LogWarning("[Quetz] " + message);
            }
        }

        /// <summary>A failure of project code, logged once per key per domain.</summary>
        public static void LogErrorOnce(string key, string message)
        {
            if (logged.Add(key))
            {
                Debug.LogError("[Quetz] " + message);
            }
        }

        /// <summary>
        /// Forgets every key logged so far, adding them to <paramref name="into"/>, so the next failure under each key logs again. Inspect All
        /// calls it before each target, so that every target logs its own failures; <see cref="RememberLogged"/> puts the keys back.
        /// </summary>
        public static void ForgetLogged(ISet<string> into)
        {
            into.UnionWith(logged);
            logged.Clear();
        }

        /// <summary>Marks <paramref name="keys"/> as logged again, so the session stays quiet about failures it reported before.</summary>
        public static void RememberLogged(IEnumerable<string> keys)
        {
            logged.UnionWith(keys);
        }

        /// <summary>The exception a reflection call wrapped, as "Type: message".</summary>
        public static string Describe(Exception exception)
        {
            Exception inner = Unwrap(exception);
            return $"{inner.GetType().Name}: {inner.Message}";
        }

        /// <summary>As <see cref="Describe"/>, followed by the stack trace of the exception, so the log line locates the code that threw.</summary>
        public static string DescribeWithStack(Exception exception)
        {
            Exception inner = Unwrap(exception);
            string stack = inner.StackTrace;
            return string.IsNullOrEmpty(stack) ? Describe(inner) : Describe(inner) + "\n" + stack;
        }

        private static Exception Unwrap(Exception exception)
        {
            Exception inner = exception;
            while (inner is TargetInvocationException && inner.InnerException != null)
            {
                inner = inner.InnerException;
            }

            return inner;
        }
    }
}