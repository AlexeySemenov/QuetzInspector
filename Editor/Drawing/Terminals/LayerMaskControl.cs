using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A LayerMask (Decisions.md, K7 and D11) is a mask field over the named layers, in index order. Drawing never writes; a user change writes
    /// ~0 for Everything, 0 for Nothing, otherwise the picked named layers plus the stored bits on unnamed layers, each target keeping
    /// its own unnamed bits when several are edited at once.
    /// </summary>
    internal static class LayerMaskControl
    {
        // LayerMask.LayerToName returns a new string per call, and Unity raises no event when a layer is renamed: the names are read
        // again at most once a second, shared by every LayerMask field.
        private const double RefreshSeconds = 1d;

        private static string[] layerNames = new string[0];
        private static int[] layerIndices = new int[0];
        private static double refreshedAt = double.NegativeInfinity;

        /// <summary>Draws the field in <paramref name="row"/>; true when the user changed the mask and it was written.</summary>
        public static bool Draw(Rect row, QuetzProperty node, SerializedProperty property, GUIContent label)
        {
            double now = EditorApplication.timeSinceStartup;
            if (Event.current.type == EventType.Layout && now - refreshedAt >= RefreshSeconds || layerNames.Length == 0)
            {
                refreshedAt = now;
                RefreshLayers();
            }

            using (PropertyScope scope = new PropertyScope(row, label, property))
            {
                int stored = property.intValue;
                int compact = 0;
                int namedBits = 0;
                for (int i = 0; i < layerIndices.Length; i++)
                {
                    int bit = 1 << layerIndices[i];
                    namedBits |= bit;
                    if ((stored & bit) != 0)
                    {
                        compact |= 1 << i;
                    }
                }

                bool mixed = property.hasMultipleDifferentValues;
                EditorGUI.BeginChangeCheck();
                int picked;
                using (new MixedValueScope(mixed))
                {
                    picked = EditorGUI.MaskField(row, scope.Label, compact, layerNames);
                }

                if (!EditorGUI.EndChangeCheck())
                {
                    return false;
                }

                int value = Compose(picked, stored, namedBits);
                if (value == stored && !mixed)
                {
                    return false;
                }

                QuetzPropertyTree tree = node.Tree;
                if (tree.Targets.Length == 1)
                {
                    property.intValue = value;
                    return true;
                }

                WritePerTarget(tree, property.propertyPath, picked, namedBits);
                return true;
            }
        }

        /// <summary>The mask a pick writes over <paramref name="stored"/>: Everything, Nothing, or the picked named layers plus the unnamed bits.</summary>
        private static int Compose(int picked, int stored, int namedBits)
        {
            if (picked == -1)
            {
                return ~0;
            }

            if (picked == 0)
            {
                return 0;
            }

            int value = stored & ~namedBits;
            for (int i = 0; i < layerIndices.Length; i++)
            {
                if ((picked & (1 << i)) != 0)
                {
                    value |= 1 << layerIndices[i];
                }
            }

            return value;
        }

        private static void WritePerTarget(QuetzPropertyTree tree, string path, int picked, int namedBits)
        {
            tree.ApplyIfModified();
            foreach (Object target in tree.Targets)
            {
                using (SerializedObject single = new SerializedObject(target))
                {
                    SerializedProperty own = single.FindProperty(path);
                    if (own == null)
                    {
                        continue;
                    }

                    int value = Compose(picked, own.intValue, namedBits);
                    if (value == own.intValue)
                    {
                        continue;
                    }

                    own.intValue = value;
                    single.ApplyModifiedProperties();
                }
            }

            tree.ResyncAfterExternalWrite();
        }

        private static void RefreshLayers()
        {
            int count = 0;
            for (int i = 0; i < 32; i++)
            {
                count += string.IsNullOrEmpty(LayerMask.LayerToName(i)) ? 0 : 1;
            }

            if (layerNames.Length != count)
            {
                layerNames = new string[count];
                layerIndices = new int[count];
            }

            int next = 0;
            for (int i = 0; i < 32; i++)
            {
                string name = LayerMask.LayerToName(i);
                if (!string.IsNullOrEmpty(name))
                {
                    layerNames[next] = name;
                    layerIndices[next] = i;
                    next++;
                }
            }
        }
    }
}