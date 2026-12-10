using System.Collections.Generic;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Unity
{
    /// <summary>Unity's own choice for one serialized property: its property drawer, whether that drawer has IMGUI, and its decorators.</summary>
    internal readonly struct UnityDrawerInfo
    {
        /// <summary>Unity's drawer instance, with fieldInfo and attribute set, or null.</summary>
        public readonly PropertyDrawer Drawer;

        public readonly bool HasImgui;

        public readonly bool IsAttributeBound;

        /// <summary>More than one drawer on the property: Quetz never skips its decorators and draws it whole.</summary>
        public readonly int DrawerCount;

        /// <summary>Unity's decorator drawers, or null when there are none.</summary>
        public readonly List<DecoratorDrawer> Decorators;

        public UnityDrawerInfo(PropertyDrawer drawer, bool hasImgui, bool isAttributeBound, int drawerCount, List<DecoratorDrawer> decorators)
        {
            Drawer = drawer;
            HasImgui = hasImgui;
            IsAttributeBound = isAttributeBound;
            DrawerCount = drawerCount;
            Decorators = decorators;
        }

        public bool HasDrawer => Drawer != null;

        public bool HasDecorators => Decorators != null && Decorators.Count > 0;
    }
}