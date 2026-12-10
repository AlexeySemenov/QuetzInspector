using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing
{
    /// <summary>
    /// A built-in editor icon in the current skin's variant (the dark skin's d_ texture), loaded once per skin through
    /// EditorGUIUtility.FindTexture. IconContent keeps the texture it loaded first for the whole domain, and an editor-theme switch reloads no
    /// domain, so an icon taken from it keeps the old skin.
    /// </summary>
    internal sealed class SkinIcon
    {
        private readonly string name;
        private Texture light;
        private Texture dark;
        private bool lightLoaded;
        private bool darkLoaded;

        public SkinIcon(string name)
        {
            this.name = name;
        }

        /// <summary>The icon for the current skin; null when the editor has no icon of that name.</summary>
        public Texture Image
        {
            get
            {
                // FindTexture answers the current skin's variant, so each skin's texture is loaded while that skin is current; a texture Unity
                // unloaded is loaded again.
                if (EditorGUIUtility.isProSkin)
                {
                    if (!darkLoaded || (object)dark != null && dark == null)
                    {
                        darkLoaded = true;
                        dark = EditorGUIUtility.FindTexture(name);
                    }

                    return dark;
                }

                if (!lightLoaded || (object)light != null && light == null)
                {
                    lightLoaded = true;
                    light = EditorGUIUtility.FindTexture(name);
                }

                return light;
            }
        }
    }
}