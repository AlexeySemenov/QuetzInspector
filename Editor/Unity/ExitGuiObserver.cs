using System;
using PD.QuetzInspector.Editor.Resolvers;

namespace PD.QuetzInspector.Editor.Unity
{
    /// <summary>
    /// Tells GUI scopes that an ExitGUIException is unwinding when Unity's own flag cannot be read. The tree's draw wraps its body in
    /// an exception filter that calls <see cref="Observe"/>: filters run before the finally blocks below them, so the scopes see the
    /// flag while they dispose. The filter never catches anything.
    /// </summary>
    internal static class ExitGuiObserver
    {
        public static bool IsExiting { get; private set; }

        public static bool Observe(Exception exception)
        {
            IsExiting = InvokeGuard.IsExitGui(exception);
            return false;
        }

        public static void Reset()
        {
            IsExiting = false;
        }
    }
}