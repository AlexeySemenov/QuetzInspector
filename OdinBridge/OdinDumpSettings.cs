using System.Collections.Generic;
using System.Globalization;
using PD.QuetzInspector.Editor.Diagnostics;
using Sirenix.OdinInspector.Editor;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// The Odin settings a dump changes for its duration and puts back afterwards, and the per-user settings it records in the
    /// header. Persistent context caching is turned off so stored foldout states neither shape the dump nor get overwritten by
    /// the forced-expansion pass; foldout animation is turned off so rects do not depend on timing. Both are per-user values
    /// shared by every project on the machine, so the host guarantees that <see cref="Restore"/> runs.
    /// </summary>
    internal sealed class OdinDumpSettings
    {
        private bool cachingWasEnabled;
        private float foldoutAnimationDuration;
        private bool restored;

        public static OdinDumpSettings Apply()
        {
            OdinDumpSettings settings = new OdinDumpSettings
            {
                cachingWasEnabled = PersistentContextCache.Instance.EnableCaching,
                foldoutAnimationDuration = GeneralDrawerConfig.Instance.GUIFoldoutAnimationDuration
            };

            if (settings.cachingWasEnabled)
            {
                PersistentContextCache.Instance.EnableCaching = false;
            }

            if (settings.foldoutAnimationDuration != 0f)
            {
                GeneralDrawerConfig.Instance.GUIFoldoutAnimationDuration = 0f;
            }

            return settings;
        }

        /// <summary>The drawer preferences that shape a dump, as they were when it started, so dumps from different machines can be told apart.</summary>
        public List<GoldenMasterSetting> Describe()
        {
            GeneralDrawerConfig config = GeneralDrawerConfig.Instance;
            return new List<GoldenMasterSetting>
            {
                Setting("PersistentContextCache.EnableCaching", cachingWasEnabled),
                Setting("GeneralDrawerConfig.GUIFoldoutAnimationDuration", foldoutAnimationDuration.ToString(CultureInfo.InvariantCulture)),
                Setting("GeneralDrawerConfig.ShowMonoScriptInEditor", config.ShowMonoScriptInEditor),
                Setting("GeneralDrawerConfig.ExpandFoldoutByDefault", config.ExpandFoldoutByDefault),
                Setting("GeneralDrawerConfig.OpenListsByDefault", config.OpenListsByDefault),
                Setting("GeneralDrawerConfig.NumberOfItemsPrPage", config.NumberOfItemsPrPage.ToString(CultureInfo.InvariantCulture)),
                Setting("GeneralDrawerConfig.HidePagingWhileCollapsed", config.HidePagingWhileCollapsed),
                Setting("GeneralDrawerConfig.HidePagingWhileOnlyOnePage", config.HidePagingWhileOnlyOnePage),
                Setting("GeneralDrawerConfig.ShowIndexLabels", config.ShowIndexLabels),
                Setting("GeneralDrawerConfig.ShowItemCount", config.ShowItemCount),
                Setting("GeneralDrawerConfig.ShowExpandButton", config.ShowExpandButton),
                Setting("GeneralDrawerConfig.ShowPagingInTables", config.ShowPagingInTables),
                Setting("GeneralDrawerConfig.ShowPrefabModifiedValueBar", config.ShowPrefabModifiedValueBar)
            };
        }

        public void Restore()
        {
            if (restored)
            {
                return;
            }

            restored = true;
            if (cachingWasEnabled)
            {
                PersistentContextCache.Instance.EnableCaching = true;
            }

            if (foldoutAnimationDuration != 0f)
            {
                GeneralDrawerConfig.Instance.GUIFoldoutAnimationDuration = foldoutAnimationDuration;
            }
        }

        private static GoldenMasterSetting Setting(string name, bool value)
        {
            return Setting(name, value ? "true" : "false");
        }

        private static GoldenMasterSetting Setting(string name, string value)
        {
            return new GoldenMasterSetting { name = name, value = value };
        }
    }
}