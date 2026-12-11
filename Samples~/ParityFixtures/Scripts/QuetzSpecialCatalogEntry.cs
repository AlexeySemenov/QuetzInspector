using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A second creatable entry type, so a catalog toolbar offers a choice and a catalog holds entries of two types.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Special Catalog Entry", fileName = "QuetzSpecialCatalogEntry")]
    public sealed class QuetzSpecialCatalogEntry : QuetzCatalogEntry
    {
        public float bonus = 1f;
    }
}