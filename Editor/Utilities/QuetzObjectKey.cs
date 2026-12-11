using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Utilities
{
    /// <summary>
    /// The one place a Unity object becomes an integer key (an instance id), so a change of Unity's id API between versions touches one line.
    /// </summary>
    internal static class QuetzObjectKey
    {
        public static int Of(Object item)
        {
            return item.GetInstanceID();
        }
    }
}