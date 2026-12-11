using UnityEngine;

namespace PD.QuetzInspector.Editor.State
{
    /// <summary>
    /// The list defaults where a ListDrawerSettings or TableList leaves a setting unset: the reference machine's values of Odin's general
    /// drawer settings (Decisions.md, Q12), which every golden master records in its header. One place, so a designer survey changes one file.
    /// </summary>
    internal static class ListDefaults
    {
        public static readonly int NumberOfItemsPerPage = 15;
        public static readonly bool ShowPaging = true;
        public static readonly bool HidePagingWhileCollapsed = true;
        public static readonly bool HidePagingWhileOnlyOnePage = true;
        public static readonly bool ShowItemCount = true;
        public static readonly bool ShowIndexLabels = false;
        public static readonly bool OpenListsByDefault = false;
        public static readonly bool ShowExpandButton = true;
        public static readonly bool ShowPagingInTables = false;

        /// <summary>The alternating row shades, darker row first, on the dark skin.</summary>
        public static readonly Color ZebraDarkSkinFirst = new Color(0.235f, 0.235f, 0.235f, 1f);

        public static readonly Color ZebraDarkSkinSecond = new Color(0.2f, 0.2f, 0.2f, 1f);

        /// <summary>The alternating row shades on the light skin.</summary>
        public static readonly Color ZebraLightSkinFirst = new Color(0.839f, 0.839f, 0.839f, 1f);

        public static readonly Color ZebraLightSkinSecond = new Color(0.788f, 0.788f, 0.788f, 1f);
    }
}