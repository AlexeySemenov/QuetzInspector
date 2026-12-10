using System;
using System.Reflection;

namespace PD.QuetzInspector.Migration.Steps
{
    /// <summary>
    /// Starts the Odin golden-master dump of the bridge assembly, which compiles only while Odin is installed, so the wizard reaches
    /// it by name instead of by reference and keeps compiling without Odin.
    /// </summary>
    internal static class OdinBridgeLauncher
    {
        private const string TypeName = "PD.QuetzInspector.OdinBridge.OdinGoldenMasterDumper, PD.QuetzInspector.OdinBridge";
        private const string MethodName = "StartForMigration";

        public static bool IsAvailable => Find() != null;

        /// <summary>Starts the dump; <paramref name="completed"/> gets 0 when it was written. False, with the reason, when the bridge is absent.</summary>
        public static bool TryStart(string outputPath, Action<int> completed, out string error)
        {
            MethodInfo method = Find();
            if (method == null)
            {
                error = "the Odin bridge assembly is not loaded; it compiles only while ODIN_INSPECTOR is defined";
                return false;
            }

            try
            {
                method.Invoke(null, new object[] { outputPath, completed });
            }
            catch (TargetInvocationException exception)
            {
                // The process boundary of a reflected call: the dump's own failure is reported, not thrown through the wizard.
                error = exception.InnerException?.Message ?? exception.Message;
                return false;
            }

            error = null;
            return true;
        }

        private static MethodInfo Find()
        {
            Type type = Type.GetType(TypeName, false);
            return type?.GetMethod(MethodName, BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(string), typeof(Action<int>) }, null);
        }
    }
}