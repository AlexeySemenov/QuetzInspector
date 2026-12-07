using System;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>Decides which types Quetz draws; every other type keeps Unity's default inspector.</summary>
    internal static class QuetzActivation
    {
        // The type-graph walk lands with the property tree; until then every type keeps Unity's default inspector.
        public static bool IsActivated(Type type)
        {
            return false;
        }
    }
}