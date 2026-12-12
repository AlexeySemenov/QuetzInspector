#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 6: a ScriptableObject whose members carry PreviewField, held through a null auto-property inside a managed reference
    // (QuetzValueReferenceFixture). No asset of this type exists.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Preview Asset", fileName = "QuetzPreviewAsset")]
    public sealed class QuetzPreviewAsset : ScriptableObject
    {
        [PropertyOrder(-1)] [Delayed] public string id;
        public bool ownedByDefault;
        [PreviewField(ObjectFieldAlignment.Right)] public Sprite icon;
        [PreviewField(ObjectFieldAlignment.Right)] public Material material;
        public Color swatch;
    }
}