#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Shapes where Quetz departs from Odin on purpose, or where Odin's answer is still open (Decisions.md, Fixture gaps). Kept out of
    // QuetzAttributeFixture so that type can compare exact: entries of this type are expected to need allowlist rows, each named
    // after its departure, or to answer a question once Odin has been dumped. No collection member.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Edge Cases", fileName = "QuetzEdgeFixture")]
    public sealed class QuetzEdgeFixture : ScriptableObject
    {
        // D5, Q06 Left: the B asset differs here, so the pair disagrees (A in range, B out of range; A assigned, B null).
        [MinValue(0)] public int secondOnlyBelowMin;
        [Required] public ScriptableObject secondOnlyRequired;
        [ValidateInput(nameof(IsPositive), "Fails on the B asset only.")] public int secondOnlyInvalid = 1;

        // Q02 Left: coupled bounds that cross, declared in both orders.
        public float lowBound = 5f;
        public float highBound = 1f;
        [MinValue("@lowBound"), MaxValue("@highBound")] public float crossed = 3f;
        [MaxValue("@highBound"), MinValue("@lowBound")] public float crossedReversed = 3f;

        // Q05 Left and A6: a Unity attribute drawer under a Header with a message; D13: a Header above a Unity [Min] row.
        [Header("Header Above Range")] [Range(0f, 1f)] [InfoBox("Message on a Range row.")] public float rangeWithMessage = 0.5f;
        [Header("Header Above Min")] [Min(0f)] public float headerAboveMin;

        // The plan's ValidateInput signatures (Resolver section): a validator that passes shows no box only when the inspector binds
        // it, so the dump tells which shapes each inspector binds. Odin's published example uses the nullable message type.
        [ValidateInput(nameof(PassesWithMessage))] public int bindsRefMessage;
        [ValidateInput(nameof(PassesWithNullableType))] public int bindsRefNullableType;
        [ValidateInput(nameof(PassesWithType))] public int bindsRefType;

        // D14: margins are ignored. MinMaxSlider without fields: a constructor form no project uses.
        [HorizontalGroup("Margins", 0, 10, 10)] public int marginLeftColumn;
        [HorizontalGroup("Margins")] public int marginRightColumn;
        [MinMaxSlider(0f, 1f)] public Vector2 sliderWithoutFields = new Vector2(0.25f, 0.75f);

        // Odin lays the three columns of an InlineProperty host out wider than the value column (a 333 px row from x 183 at 450 px,
        // on both Unity versions): reproduce it or record a departure.
        [InlineProperty] public QuetzGroupFixture.TierRow inlineTier = new QuetzGroupFixture.TierRow();

        private bool IsPositive(int value)
        {
            return value > 0;
        }

        private bool PassesWithMessage(int value, ref string message)
        {
            message = "Unexpected: the validator passed.";
            return true;
        }

        private bool PassesWithNullableType(int value, ref string message, ref InfoMessageType? messageType)
        {
            messageType = InfoMessageType.Warning;
            return true;
        }

        private bool PassesWithType(int value, ref string message, ref InfoMessageType messageType)
        {
            messageType = InfoMessageType.Warning;
            return true;
        }
    }
}