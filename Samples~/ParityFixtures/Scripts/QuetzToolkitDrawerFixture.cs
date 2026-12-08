using System;
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A field whose type has only a UI Toolkit Unity drawer, like Cinemachine 3's NoiseSettings (Decisions.md Q26). It sits
    // apart from the other fixtures because it can break the layout of the whole object.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Toolkit Drawer", fileName = "QuetzToolkitDrawerFixture")]
    public sealed class QuetzToolkitDrawerFixture : ScriptableObject
    {
        [Serializable]
        public class ToolkitOnly
        {
            public int value;
        }

        public int before;
        public ToolkitOnly toolkitOnly = new ToolkitOnly();
        public int after;
    }
}