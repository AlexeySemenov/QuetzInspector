using System;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 3 groups, Title variants and button sizes, with no collection member (full model and geometry comparison). Buttons
    // append "<object name>:<button>" to QuetzBehaviourFixture.Calls.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Groups", fileName = "QuetzGroupFixture")]
    public sealed class QuetzGroupFixture : ScriptableObject
    {
        // A three-column row of VerticalGroup columns: one HorizontalGroup row of three columns, each a Unity Header over a field without
        // a label, then a plain field.
        [Serializable]
        public class TierRow
        {
            [HorizontalGroup("Params")] [VerticalGroup("Params/TopSpeed")] [Header("TopSpeed")] [HideLabel]
            public int TopSpeed;
            [VerticalGroup("Params/Acceleration")] [Header("Acceleration")] [HideLabel]
            public int Acceleration;
            [VerticalGroup("Params/Handling")] [Header("Handling")] [HideLabel]
            public int Handling;
            public int Cost;
        }

        [Serializable]
        public class SymmetrySettings
        {
            public bool mirrorX = true;
            public float offset;
        }

        public bool hideFlagged = true;

        // API 17, 18; Q16, Q29, L8. The three-column row at the root, inside a composite, and inline without a label.
        [HorizontalGroup("Params")] [VerticalGroup("Params/TopSpeed")] [Header("TopSpeed")] [HideLabel] public int topSpeed = 100;
        [VerticalGroup("Params/Acceleration")] [Header("Acceleration")] [HideLabel] public int acceleration = 10;
        [VerticalGroup("Params/Handling")] [Header("Handling")] [HideLabel] public int handling = 5;
        public int cost = 250;
        public TierRow tier = new TierRow();
        [InlineProperty, HideLabel] public TierRow hiddenLabelTier = new TierRow();
        [HorizontalGroup("Stack")] [VerticalGroup("Stack/Left")] public int stackedA;
        [VerticalGroup("Stack/Left")] public int stackedB;
        [VerticalGroup("Stack/Right")] [LabelWidth(40)] public string stackedNarrow;
        [HorizontalGroup("Dropped")] [VerticalGroup("Dropped/Left")] [Header("Hidden Column Header")] [HideIf(nameof(hideFlagged))] public int droppedColumn;
        [VerticalGroup("Dropped/Right")] [Header("Shown Column Header")] public int keptColumn;
        [HorizontalGroup("Pixels", 120)] public int pixelColumn;
        [HorizontalGroup("Pixels")] public int autoColumn;
        [HorizontalGroup("Share", Width = 0.3f)] [LabelWidth(30)] public int shareColumn;
        [HorizontalGroup("Share")] [Title("Title In A Column")] public int titledColumn;

        // API 19; K4. BoxGroup over reflected members, with a bound and a message inside it.
        [ShowInInspector] [BoxGroup("Preview")] [MinValue(1)] [LabelText("Stage")] [InfoBox("Enter a positive stage number.", InfoMessageType.Warning, nameof(HasPreviewError))]
        private int previewStage = 0;
        [ShowInInspector] [BoxGroup("Preview")] [ReadOnly] [LabelText("Level")] private ScriptableObject PreviewLevel => null;
        [BoxGroup("Unlabelled", false)] public int unlabelledBox;
        [BoxGroup("Centered", true, true)] public int centeredBox;

        // Nested paths three deep: a VerticalGroup column of a HorizontalGroup row inside a BoxGroup.
        [BoxGroup("Outer")] public int outerFirst;
        [HorizontalGroup("Outer/Row")] [VerticalGroup("Outer/Row/Left")] public int outerLeftA;
        [VerticalGroup("Outer/Row/Left")] public int outerLeftB;
        [VerticalGroup("Outer/Row/Right")] public int outerRight;

        // API 21; Q27, Q29. Every Title constructor argument, Title with Header in both orders, Title on a hidden member and on
        // an InlineProperty HideLabel composite.
        [Title("Plain Title")] public int titlePlain;
        [Title("Title With Subtitle", "Subtitle")] public int titleSubtitle;
        [Title("Title Without Line", null, TitleAlignments.Left, false)] public int titleNoLine;
        [Title("Title Not Bold", null, TitleAlignments.Left, true, false)] public int titleNotBold;
        [Title("Title On Member")] [Header("Header On Member")] public int titleAndHeader;
        [Header("Header Before Title")] [Title("Title After Header")] public int headerAndTitle;
        [Title("Title On Hidden Member")] [HideIf(nameof(hideFlagged))] public int titleHidden;
        [SerializeField] [Title("Symmetry")] [HideLabel] [InlineProperty] private SymmetrySettings symmetry = new SymmetrySettings();
        [Title("Debug Preview")] [ShowInInspector, ReadOnly] private int DebugValue => 3;

        // API 20, 38, 39. Button sizes, ButtonGroup (named and default), a TitleGroup holding an InfoBox and a HorizontalGroup of
        // buttons under EnableIf.
        [TitleGroup("Titled")] public int titleGrouped;
        [HorizontalGroup("Titled/Row"), HideLabel] public int titledRowA;
        [HorizontalGroup("Titled/Row"), HideLabel] public int titledRowB;

        private bool HasPreviewError => previewStage < 1;

        private bool CanPreview => Application.isPlaying;

        [Button]
        private void Plain()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":Plain");
        }

        [Button("Named")]
        private void NamedButton()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":Named");
        }

        [Button("Large", ButtonSizes.Large)]
        private void LargeButton()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":Large");
        }

        [ButtonGroup("PointNav")]
        private void FocusPrevious()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":FocusPrevious");
        }

        [ButtonGroup("PointNav")]
        private void FocusNext()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":FocusNext");
        }

        [ButtonGroup]
        private void DefaultGroupA()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":DefaultGroupA");
        }

        [ButtonGroup]
        private void DefaultGroupB()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":DefaultGroupB");
        }

        [TitleGroup("Debug Group")]
        [InfoBox("In Play Mode, open the scene to preview the flight.")]
        [HorizontalGroup("Debug Group/Scenarios"), Button("1 x 5"), EnableIf(nameof(CanPreview))]
        private void PreviewOne()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":PreviewOne");
        }

        [HorizontalGroup("Debug Group/Scenarios"), Button("2 x 5"), EnableIf(nameof(CanPreview))]
        private void PreviewTwo()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":PreviewTwo");
        }
    }
}