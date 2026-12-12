using System;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 6: PreviewField(Left) at its default size on a Sprite, set and null, at the root and in the elements of a struct list
    // drawn with ElementColor.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Preview Row", fileName = "QuetzPreviewRowFixture")]
    public sealed class QuetzPreviewRowFixture : ScriptableObject
    {
        [Serializable]
        public struct Row
        {
            public string title;
            [PreviewField(ObjectFieldAlignment.Left)] public Sprite icon;
            public float share;
            public Color color;
            public int[] steps;
        }

        [PreviewField(ObjectFieldAlignment.Left)] public Sprite icon;
        [PreviewField(ObjectFieldAlignment.Left)] public Sprite emptyIcon;
        public int[] deltas = new int[0];
        [ListDrawerSettings(ElementColor = nameof(GetRowColor))] public Row[] rows = new Row[0];

        private Color GetRowColor(int index)
        {
            Color color = rows[index].color;
            return new Color(color.r, color.g, color.b, 0.2f);
        }
    }
}