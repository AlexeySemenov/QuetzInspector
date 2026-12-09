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
    // Every attribute form the package supports, in one asset. It compiles against Odin
    // and against Quetz, so the same asset gives the golden master for both. The namespace must stay outside
    // PD.QuetzInspector: C# finds types in enclosing namespaces before using directives, so inside it the fixture
    // would bind Quetz attributes even while Odin is installed.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Forms", fileName = "QuetzFormsFixture")]
    public sealed class QuetzFormsFixture : ScriptableObject
    {
        public enum Kind
        {
            First,
            Second
        }

        [Flags]
        public enum Mask
        {
            None = 0,
            A = 1,
            B = 2
        }

        private const float LimitConst = 5f;

        [Serializable]
        [InlineProperty(LabelWidth = 90)]
        public struct InlineValue
        {
            [HorizontalGroup, HideLabel] public int Amount;
            [HorizontalGroup, HideLabel] public Kind Kind;
        }

        [Serializable]
        public class Row
        {
            [MinValue(0)] public int Count;
            [LabelWidth(40)] public string Name;
        }

        public interface IPolymorphic
        {
        }

        [Serializable]
        public class PolymorphicA : IPolymorphic
        {
            [MinValue("@Limit")] public float Value;
            public float Limit = 1f;
        }

        [Title("Numbers")]
        [MinValue(0f)] public float minFloat;
        [MinValue(1)] public int minInt;
        [MinValue(0.5)] public double minDouble;
        [MinValue(float.Epsilon)] public float minEpsilon;
        [MinValue("@minFloat"), MaxValue("@maxFloat")] public float between;
        [MaxValue(10f)] public float maxFloat = 10f;
        [MaxValue(LimitConst)] public float maxConst;
        [MaxValue(3)] public int maxInt;
        [field: SerializeField, MinValue(1)] public int AutoProperty { get; private set; } = 1;
        [MinMaxSlider(0f, 1f, true)] public Vector2 range01;
        [MinMaxSlider(0f, LimitConst, true)] public Vector2 rangeConst;
        [SuffixLabel("m", Overlay = true)] public float overlaySuffix;
        [SuffixLabel("s", Overlay = false)] public float suffix;

        [Title("Validation")]
        [Required] public GameObject required;
        [ValidateInput(nameof(IsPositive), "Must be positive.")] public int validated;
        [ValidateInput("IsPositive", "Must be positive.")] public int validatedByString;
        [InfoBox("Plain information.")] public int infoPlain;
        [InfoBox("$Message", InfoMessageType.Error, nameof(HasMessage))] public int infoDollar;
        [InfoBox("@GetMessage()", InfoMessageType.Error, VisibleIf = "@HasMessage()")] public int infoExpression;
        [InfoBox("Watch out.", InfoMessageType.Warning, nameof(hasWarning))] public bool hasWarning;
        [InfoBox("@errorMessage", InfoMessageType.Error, VisibleIf = "@!string.IsNullOrEmpty(errorMessage)")] public string errorMessage;
        [AssetsOnly] public GameObject assetOnly;

        [Title("Conditions")]
        public bool toggle;
        public Kind kind;
        [ShowIf(nameof(toggle))] public int shownByName;
        [ShowIf("toggle")] public int shownByString;
        [ShowIf(nameof(kind), Kind.Second)] public int shownByValue;
        [ShowIf("kind", Kind.First)] public int shownByStringValue;
        [HideIf(nameof(toggle))] public int hiddenByName;
        [HideIf("toggle")] public int hiddenByString;
        [EnableIf(nameof(toggle))] public int enabledByName;
        [EnableIf("@UnityEngine.Application.isPlaying")] public int enabledInPlayMode;
        [DisableIf(nameof(toggle))] public int disabledByName;
        [ReadOnly] public int readOnly;
        [ReadOnly] public int[] readOnlyList = Array.Empty<int>();

        [Title("Labels and layout")]
        [LabelText("Custom Label")] public int labelled;
        [HideLabel] public string noLabel;
        [PropertyOrder(-1)] public int first;
        [field: SerializeField, PropertyOrder(-1)] public int FirstAutoProperty { get; private set; }
        [MultiLineProperty(4)] public string multiLine;
        [EnumToggleButtons] public Kind toggles;
        [EnumToggleButtons] public Mask flags;
        [HorizontalGroup(0.5f)] public int halfLeft;
        [HorizontalGroup(0.5f)] public int halfRight;
        [HorizontalGroup("Row"), HideLabel] public int rowA;
        [HorizontalGroup("Row", Width = 0.3f), HideLabel] public int rowB;
        [HorizontalGroup("Params")] [VerticalGroup("Params/Left")] [Header("Left")] [HideLabel] public int columnLeft;
        [VerticalGroup("Params/Right")] [Header("Right")] [HideLabel] public int columnRight;
        [BoxGroup("Box")] public int boxed;
        [TitleGroup("Titled")] public int titleGrouped;
        [HorizontalGroup("Titled/Row"), HideLabel] public int titledRowA;
        [HorizontalGroup("Titled/Row"), HideLabel] public int titledRowB;
        [InlineProperty] public InlineValue inlineValue;
        [InlineProperty(LabelWidth = 90)] public Row inlineRow;
        [DelayedProperty, ShowInInspector] private string DelayedName { get; set; }

        [Title("Lists")]
        [ListDrawerSettings(ShowPaging = false)] public int[] noPaging = Array.Empty<int>();
        [ListDrawerSettings(DefaultExpandedState = true, ShowIndexLabels = true, ShowPaging = true)] public int[] indexed = Array.Empty<int>();
        [ListDrawerSettings(ListElementLabelName = "Name", ShowPaging = false, DraggableItems = true, ShowFoldout = true, HideAddButton = true, OnTitleBarGUI = "DrawTitleBar")]
        public Row[] titled = Array.Empty<Row>();
        [ListDrawerSettings(CustomAddFunction = "AddRow", CustomRemoveElementFunction = "RemoveRow", DefaultExpandedState = false, ListElementLabelName = "Name", NumberOfItemsPerPage = 5)]
        public List<Row> custom = new List<Row>();
        [ListDrawerSettings(CustomAddFunction = nameof(CreateRow), ShowIndexLabels = true)] public List<Row> returned = new List<Row>();
        [ListDrawerSettings(DraggableItems = false, HideAddButton = true, HideRemoveButton = true, ShowFoldout = false, ShowPaging = false)] public int[] fixedList = Array.Empty<int>();
        [ListDrawerSettings(AddCopiesLastElement = true, ShowIndexLabels = true, ShowPaging = false)] public Row[] copies = Array.Empty<Row>();
        [ListDrawerSettings(ElementColor = nameof(GetElementColor))] public int[] colored = Array.Empty<int>();
        [ListDrawerSettings(ShowPaging = false, DraggableItems = true
#if UNITY_EDITOR
            , OnBeginListElementGUI = nameof(BeginElementGUI), OnEndListElementGUI = nameof(EndElementGUI)
#endif
        )]
        public int[] elementCallbacks = Array.Empty<int>();
        [TableList] public List<Row> table = new List<Row>();
        [Searchable] public List<Row> searchable = new List<Row>();
        [SerializeReference, PropertyOrder(-1), HideReferenceObjectPicker] public List<IPolymorphic> polymorphic = new List<IPolymorphic>();
        [SerializeReference, InlineProperty] public IPolymorphic single;
        [DoNotDrawAsReference] public Row plainReference;

        [Title("Objects")]
        [InlineEditor] public ScriptableObject inlined;
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden)] public ScriptableObject[] hiddenFields = Array.Empty<ScriptableObject>();
        [InlineEditor(Expanded = true, ObjectFieldMode = InlineEditorObjectFieldModes.Foldout)] public ScriptableObject foldout;
        [PreviewField(ObjectFieldAlignment.Right)] public Sprite previewRight;
        [PreviewField(ObjectFieldAlignment.Left)] public Sprite previewLeft;
        [PreviewField(ObjectFieldAlignment.Left, Height = 100)] public Texture2D previewTall;
        [PreviewField(64, ObjectFieldAlignment.Left)] public Sprite previewInt;
        [field: PreviewField(64f, ObjectFieldAlignment.Left)] [field: SerializeField] public Sprite PreviewAutoProperty { get; private set; }
        [PreviewField] public Sprite previewDefault;
        [AssetSelector] public Material selected;
        [ShowInInspector, AssetSelector(FlattenTreeView = true)] private ScriptableObject FlatSelected { get; set; }
        [ValueDropdown(nameof(GetItems))] public int dropdown;
        [ValueDropdown(nameof(GetTypedItems))] public string typedDropdown;
        [ShowInInspector, ReadOnly] private int runtimeOnly;
        [ShowInInspector, ReadOnly, PropertyTooltip("A tooltip on a property the inspector shows.")] private string TooltipProperty => "Hover the label.";
        [ShowInInspector, ValueDropdown(nameof(GetTypes)), OnValueChanged(nameof(OnTypeChanged)), PropertyOrder(-1)] private Type PickedType { get; set; }

        [Title("Callbacks")]
        [OnValueChanged("OnChanged")] public int watched;
        [OnValueChanged(nameof(OnChanged), true)] public Row watchedDeep;
        [OnValueChanged("OnChanged", IncludeChildren = true, InvokeOnUndoRedo = false)] public Row[] watchedList = Array.Empty<Row>();

        private string Message => "Dollar message.";

        private bool HasMessage()
        {
            return false;
        }

        private string GetMessage()
        {
            return "Expression message.";
        }

        private static bool IsPositive(int value)
        {
            return value > 0;
        }

        private void DrawTitleBar()
        {
        }

        private void AddRow()
        {
            custom.Add(new Row());
        }

        private void RemoveRow(Row row)
        {
            custom.Remove(row);
        }

        private Row CreateRow()
        {
            return new Row();
        }

        private void BeginElementGUI(int index)
        {
        }

        private void EndElementGUI(int index)
        {
        }

        private Color GetElementColor(int index)
        {
            return index % 2 == 0 ? Color.white : Color.gray;
        }

        private static IEnumerable GetItems()
        {
            ValueDropdownList<int> items = new ValueDropdownList<int>();
            items.Add("One", 1);
            items.Add(2);
            return items;
        }

        private IEnumerable<ValueDropdownItem<string>> GetTypedItems()
        {
            yield return new ValueDropdownItem<string>("First", "first");
        }

        private IEnumerable<Type> GetTypes()
        {
            yield return typeof(PolymorphicA);
        }

        private void OnTypeChanged()
        {
        }

        private void OnChanged()
        {
            runtimeOnly++;
        }

        [Button]
        private void Plain()
        {
        }

        [Button("Named")]
        private void NamedButton()
        {
        }

        [Button(nameof(NamedByNameof))]
        private void NamedByNameof()
        {
        }

        [Button("Large", ButtonSizes.Large)]
        private void LargeButton()
        {
        }

        [ButtonGroup("Actions")]
        private void GroupedA()
        {
        }

        [ButtonGroup("Actions")]
        private void GroupedB()
        {
        }
    }
}