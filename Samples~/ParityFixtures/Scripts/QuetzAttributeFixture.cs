using System;
using System.Collections;
using System.Collections.Generic;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 3 value attributes, messages and pickers with no list, array, managed reference or inline editor member, so the
    // fixtures compare gives every entry of this type the full model and geometry comparison. Each block names the API.md rows
    // and Decisions.md answers it covers. Validators and handlers append "<object name>:<callback>" to QuetzBehaviourFixture.Calls.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Attributes", fileName = "QuetzAttributeFixture")]
    public sealed class QuetzAttributeFixture : ScriptableObject
    {
        public enum Kind
        {
            First,
            Second,
            Third
        }

        [Flags]
        public enum Sources
        {
            None = 0,
            Weapons = 1,
            Buildings = 2,
            Cards = 4,
            All = Weapons | Buildings | Cards
        }

        // Toggle-button widths: the widest label of NarrowFlags is narrower than WideFlags' widest, so the two enums wrap at different
        // button paddings (eight buttons each, None included).
        [Flags]
        public enum NarrowFlags
        {
            None = 0,
            Red = 1,
            Blue = 2,
            Green = 4,
            Amber = 8,
            Violet = 16,
            Copper = 32,
            Cerulean = 64
        }

        [Flags]
        public enum WideFlags
        {
            None = 0,
            Teal = 1,
            Navy = 2,
            Coral = 4,
            Plum = 8,
            Jade = 16,
            Ruby = 32,
            Honeydew = 64
        }

        private const float LimitConst = 5f;

        // A duration struct with LabelWidth and LabelText on HorizontalGroup columns.
        [Serializable]
        public struct Duration
        {
            [HorizontalGroup, LabelWidth(15), LabelText("D:")] public int Days;
            [HorizontalGroup, LabelWidth(20), LabelText("H:")] public int Hours;
            [HorizontalGroup, LabelWidth(20), LabelText("M:")] public int Minutes;
        }

        // An InlineProperty HideLabel settings host under a "$" InfoBox.
        [Serializable]
        public class Settings
        {
            [MinValue(0f)] [SuffixLabel("s", Overlay = true)] [Tooltip("Pause before the reset.")] public float idleReset = 0.05f;
            [MinValue(0.1f)] [SuffixLabel("deg", Overlay = true)] public float step = 1f;
        }

        // API 1, 2, 5, 24; Q02, Q03, D1. Values below and above their bounds stay as they are while drawn.
        [Title("Numbers")]
        [MinValue(0f)] public float minFloat;
        [MinValue(1)] public int minIntBelow;
        [MinValue(0.5)] public double minDouble = 0.5;
        [MinValue(float.Epsilon)] public float minEpsilon;
        [MinValue(0.01f)] public float centBelow;
        [MinValue(1)] public float fractionBelow = 0.3f;
        public float lowLimit;
        public float highLimit = 10f;
        [MinValue("@lowLimit"), MaxValue("@highLimit")] public float between = 3f;
        [MaxValue(10f)] public float maxFloat = 10f;
        [MaxValue(LimitConst)] public float maxConstAbove = 6f;
        [MaxValue(3)] public int maxIntAbove = 5;
        [field: SerializeField, MinValue(1)] public int AutoProperty { get; private set; }
        [MinValue(0)] public Vector4 vectorBelowMin = new Vector4(-1f, 2f, -3f, 4f);
        [MaxValue(1)] public Vector2 vectorAboveMax = new Vector2(2f, 0f);
        [MinValue(0)] public Vector3Int cellBelowMin = new Vector3Int(-1, 0, 2);
        [ShowInInspector, MinValue(1)] private int reflectedBelowMin = 0;
        [MinMaxSlider(0f, 1f, true)] public Vector2 range01 = new Vector2(0.2f, 0.8f);
        [MinMaxSlider(0f, LimitConst, true)] public Vector2 rangeConst = new Vector2(1f, 2f);
        [MinMaxSlider(0f, 1f, true)] public Vector2 sliderOutOfRange = new Vector2(-0.5f, 1.5f);
        public bool hasGlint = true;
        [ShowIf(nameof(hasGlint))] [MinMaxSlider(0f, 1f, true)] [Tooltip("Part of the motion.")] public Vector2 glintWindow = new Vector2(0.55f, 1f);
        [SuffixLabel("m", Overlay = true)] public float overlaySuffix;
        [SuffixLabel("% Max HP / s", Overlay = false)] public float longSuffix = 30f;
        [MinValue(0f)] [SuffixLabel("s", Overlay = true)] [Tooltip("Pause without movement.")] public float suffixUnderMin = -1f;
        [Header("Header Above Suffix")] [SuffixLabel("m", true)] public float suffixUnderHeader;

        // API 3, 4, 6, 15; Q05, Q06. Every message is visible on the A asset; the B asset holds the same values.
        [Title("Messages")]
        [Required] public GameObject requiredNull;
        [Required] public string requiredString;
        [Required] public ScriptableObject requiredSet;
        [Header("Header Above Message")] [Required] public GameObject requiredUnderHeader;
        [Space(24)] [Required] public GameObject requiredUnderSpace;
        [ValidateInput(nameof(IsPositive), "Must be positive.")] public int validated;
        [ValidateInput("IsPositive", "Must be positive.")] public int validatedByString;
        [ValidateInput(nameof(AlwaysFalse))] public int validateDefaultText;
        [ValidateInput(nameof(AlwaysFalse), "Warning severity.", InfoMessageType.Warning)] public int validateWarning;
        [ValidateInput(nameof(AlwaysFalse), "Info severity.", InfoMessageType.Info)] public int validateInfo;
        [ValidateInput(nameof(AlwaysFalse), "None severity.", InfoMessageType.None)] public int validateNone;
        [ValidateInput(nameof(FailsWithMessage), "Default text, replaced.")] public int validateRefMessage;
        [ValidateInput(nameof(FailsWithMessageAndType), "Default text, replaced.")] public int validateRefNullableType;
        [ValidateInput(nameof(StaticBaseless))] public int validateStatic = 1;
        [InfoBox("Plain information.")] public int infoPlain;
        [InfoBox("Warning box.", InfoMessageType.Warning)] public int infoWarning;
        [InfoBox("Error box.", InfoMessageType.Error)] public int infoError;
        [InfoBox("None box.", InfoMessageType.None)] public int infoNone;
        [InfoBox("$DollarProperty", InfoMessageType.Error, nameof(HasDollar))] public int infoDollarProperty;
        [InfoBox("$dollarField", InfoMessageType.Error, nameof(hasDollarField))] public int infoDollarField;
        [InfoBox("$DollarMethod", InfoMessageType.Warning, nameof(HasDollarMethod))] public int infoDollarMethod;
        [InfoBox("@GetMessage()", InfoMessageType.Error, VisibleIf = "@HasMessage()")] public int infoExpression;
        [InfoBox("@errorMessage", InfoMessageType.Error, VisibleIf = "@!string.IsNullOrEmpty(errorMessage)")] public string errorMessage = "Expression error text.";
        [InfoBox("@emptyMessage", InfoMessageType.Error, VisibleIf = "@!string.IsNullOrEmpty(emptyMessage)")] public string emptyMessage;
        [InfoBox("First box.")] [InfoBox("Second box.", InfoMessageType.Warning)] public int twoBoxes;
        [InfoBox("Info box declared first.")] [ValidateInput(nameof(AlwaysFalse), "Validate input declared second.")] [MinValue(10)] public int infoThenValidators;
        [MinValue(10)] [ValidateInput(nameof(AlwaysFalse), "Validate input declared after MinValue.")] public int minThenValidate;
        [Required] [InfoBox("Info box declared after Required.")] public GameObject requiredThenInfo;
        [InfoBox("A message long enough to wrap onto a second line at the width of a 450 pixel inspector, so its box grows.")] public int wrapping;
        [ValidateInput(nameof(AlwaysFalse), "A validation message long enough to wrap onto a second line at the width of a 450 pixel inspector.")] public int wrappingValidation;
        [Required] [AssetsOnly] [ValidateInput(nameof(IsAssigned), "An asset is needed.")] public GameObject stackedValidators;
        [AssetsOnly] public GameObject assetsOnlyNull;
        [AssetsOnly] public ScriptableObject assetsOnlyAsset;
        [Min(0f)] [Tooltip("Acceleration per degree.")] [InfoBox("Shown above a Unity [Min] row.", InfoMessageType.Warning, nameof(hasDollarField))] public float infoOnMinRow = 0.3f;
        [SerializeField] [InlineProperty] [HideLabel] [InfoBox("$SettingsError", InfoMessageType.Error, nameof(HasSettingsError))] private Settings settings = new Settings();
        [Header("Header Above Drawer Leaf")] [InfoBox("Message on a drawer-backed leaf.")] [ValidateInput(nameof(RejectDrawn), "Invalid drawer-backed value.")]
        public QuetzBehaviourFixture.UnityDrawn drawnLeaf = new QuetzBehaviourFixture.UnityDrawn();

        // API 16, 22, 27, 40; Q16, Q27. Odin's own TextArea drawer (K5) is checked here too.
        [Title("Labels and text")]
        [LabelWidth(40)] public string narrowLabel;
        public Duration duration;
        [InlineProperty] [HideLabel] public Duration inlineDuration;
        [MultiLineProperty(4)] public string multiLine = "first\nsecond";
        [MultiLineProperty] public string multiLineDefault;
        [ShowInInspector, ReadOnly, MultiLineProperty(2), LabelText("Preview")] private string PreviewText => "line one\nline two";
        [PropertyTooltip("A tooltip on a serialized field.")] public int tooltipField;
        [TextArea] public string notes = "First line\nSecond line";
        [TextArea(2, 4)] [Tooltip("{0} is the display name.")] public string hint;
        [TextArea(1, 4)] public string wrappedNotes = "A note that wraps over three lines in the text area of this inspector, so the row grows with the text it holds.";

        // API 7, 28, 33, 34; Q17, Q18, Q19, Q20. Object values stay null, so previews are the empty square.
        [Title("Pickers")]
        [EnumToggleButtons] public Kind toggles = Kind.Second;
        [Header("Reward List")] [Tooltip("Categories.")] [EnumToggleButtons] public Sources sources = Sources.All;
        [EnumToggleButtons] public Sources partialSources = Sources.Weapons | Sources.Cards;
        [EnumToggleButtons] public NarrowFlags narrowToggles = NarrowFlags.Red;
        [EnumToggleButtons] public WideFlags wideToggles = WideFlags.Teal;
        [PreviewField(ObjectFieldAlignment.Right)] public Sprite previewRight;
        [PreviewField(ObjectFieldAlignment.Left)] public Sprite previewLeft;
        [PreviewField(ObjectFieldAlignment.Left, Height = 100)] public Texture2D previewTall;
        [PreviewField(64, ObjectFieldAlignment.Left)] public Sprite previewInt;
        [field: PreviewField(64f, ObjectFieldAlignment.Left)] [field: SerializeField] public Sprite PreviewAutoProperty { get; private set; }
        [PreviewField] [Tooltip("Shown in the battle interface.")] public Sprite previewDefault;
        [PreviewField(ObjectFieldAlignment.Left)] public GameObject previewPrefab;
        [PreviewField(ObjectFieldAlignment.Left)] public Material previewMaterial;
        [AssetSelector] public Material selected;
        [AssetSelector(FlattenTreeView = true)] public ScriptableObject flatSelected;
        [ShowInInspector, AssetSelector(FlattenTreeView = true)] private IQuetzBehaviourAsset InterfaceAsset { get; set; }
        [ValueDropdown(nameof(GetQualityLevels))] public int quality;
        [ValueDropdown(nameof(GetTypedItems))] public string typedDropdown = "first";
        [ValueDropdown(nameof(GetObjectItems))] public ScriptableObject objectDropdown;
        [ValueDropdown(nameof(RankOptions))] public string rank;
        [ShowInInspector, LabelText("Chosen Sprite"), ValueDropdown(nameof(spriteSources))] private Sprite pickedSprite = null;
        [ValueDropdown(nameof(ManyItems))] public int searchable;
        [ShowInInspector, ValueDropdown(nameof(GetTypes))] private Type PickedType { get; set; }

        // API 9-12 (expression forms); K3.
        [Title("Conditions")]
        public bool toggle = true;
        public Kind kind = Kind.Second;
        [ShowIf("@toggle")] public int shownByExpression;
        [HideIf("@HasMessage()")] public int hiddenByCall;
        [ShowIf("@!string.IsNullOrEmpty(errorMessage)")] public int shownByNegatedString;
        [DisableIf("@toggle")] public int disabledByExpression;
        [EnableIf("@UnityEngine.Application.isPlaying")] public int enabledInPlayMode;
        [ShowIf(nameof(kind), Kind.Second)] public int shownByEnumValue;
        [EnableIf(nameof(kind), Kind.First)] public int enabledByEnumValue;

        private readonly Sprite[] spriteSources = new Sprite[0];
        private string dollarField = "Dollar field.";
        private bool hasDollarField = true;

        private string DollarProperty => "Dollar property.";

        private bool HasDollar => true;

        private string SettingsError => settings == null ? "Settings are missing." : "Settings error.";

        private bool HasSettingsError => SettingsError != null;

        private string DollarMethod()
        {
            return hasDollarField ? "Dollar method." : dollarField;
        }

        private bool HasDollarMethod()
        {
            return true;
        }

        private bool HasMessage()
        {
            return reflectedBelowMin < 1;
        }

        private string GetMessage()
        {
            return "Expression message.";
        }

        private bool IsPositive(int value)
        {
            QuetzBehaviourFixture.Calls.Add(name + ":IsPositive");
            return value > 0;
        }

        private static bool AlwaysFalse(int value)
        {
            return false;
        }

        private static bool StaticBaseless(int value)
        {
            return value > 0;
        }

        private static bool IsAssigned(GameObject value)
        {
            return value != null;
        }

        private static bool RejectDrawn(QuetzBehaviourFixture.UnityDrawn value)
        {
            return false;
        }

        private bool FailsWithMessage(int value, ref string message)
        {
            message = "Set by the validator: " + value;
            return false;
        }

        private bool FailsWithMessageAndType(int value, ref string message, ref InfoMessageType? messageType)
        {
            message = "Set by the validator with a type: " + value;
            messageType = InfoMessageType.Warning;
            return false;
        }

        private static IEnumerable GetQualityLevels()
        {
            ValueDropdownList<int> levels = new ValueDropdownList<int>();
            levels.Add("Low", 0);
            levels.Add("High", 1);
            levels.Add(2);
            return levels;
        }

        private IEnumerable<ValueDropdownItem<string>> GetTypedItems()
        {
            yield return new ValueDropdownItem<string>("First", "first");
            yield return new ValueDropdownItem<string>("Second", "second");
        }

        private IEnumerable<ValueDropdownItem<ScriptableObject>> GetObjectItems()
        {
            yield return new ValueDropdownItem<ScriptableObject>("Self", this);
        }

        private ValueDropdownList<string> RankOptions()
        {
            ValueDropdownList<string> options = new ValueDropdownList<string>();
            options.Add("Low", "low");
            options.Add("High", "high");
            return options;
        }

        private static IEnumerable<int> ManyItems()
        {
            for (int i = 0; i < 12; i++)
            {
                yield return i;
            }
        }

        private static IEnumerable<Type> GetTypes()
        {
            yield return typeof(QuetzAttributeFixture);
            yield return typeof(QuetzGroupFixture);
        }

        [Button("Preview In Play Mode"), EnableIf("@UnityEngine.Application.isPlaying")]
        private void PreviewInPlayMode()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":PreviewInPlayMode:" + (pickedSprite != null));
        }
    }
}