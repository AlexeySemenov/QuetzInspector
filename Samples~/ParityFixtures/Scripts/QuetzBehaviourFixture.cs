using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // The shapes behind the behaviour questions in Documentation~/Decisions.md; each block names its questions.
    // Callbacks append "<object name>:<callback>" to Calls, so a probe can tell when, how often and for which target
    // one ran.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Behaviour", fileName = "QuetzBehaviourFixture")]
    public sealed class QuetzBehaviourFixture : QuetzBehaviourFixtureBase
    {
        public static readonly List<string> Calls = new List<string>();
        public static int DropdownItemCount = 10;

        public enum Kind
        {
            First,
            Second
        }

        public enum NamedKind
        {
            [InspectorName("Alpha (renamed)")] Alpha,
            Beta
        }

        [Flags]
        public enum Composite
        {
            None = 0,
            [InspectorName("A (renamed)")] A = 1,
            B = 2,
            C = 4,
            AB = A | B,
            All = A | B | C
        }

        public interface IShape
        {
        }

        [Serializable]
        public class Circle : IShape
        {
            public float radius = 1f;
        }

        [Serializable]
        public class BigCircle : Circle
        {
            public float rim = 0.5f;
        }

        [Serializable]
        public class Square : IShape
        {
            public float side = 2f;
            public Row inner = new Row();
        }

        public class Unmarked : IShape
        {
            public int value = 7;
        }

        [Serializable]
        public abstract class AbstractShape : IShape
        {
            public int baseValue;
        }

        [Serializable]
        public class DerivedShape : AbstractShape
        {
            public int derivedValue;
        }

        [Serializable]
        public class ShapeWithoutDefaultConstructor : IShape
        {
            public int value;

            public ShapeWithoutDefaultConstructor(int value)
            {
                this.value = value;
            }
        }

        [Serializable]
        public class GenericShape<T> : IShape
        {
            public T value;
        }

        [Serializable]
        public class Row
        {
            public string Name;
            public int count;
        }

        [Serializable]
        public class NarrowRow
        {
            [LabelWidth(40)] public string Name;
            public int count;
        }

        [Serializable]
        public class GroupedHost
        {
            [HorizontalGroup] public int left;
            [HorizontalGroup] public int right;
        }

        [Serializable]
        public struct Pair
        {
            public int left;
            public int right;
        }

        [Serializable]
        public class Initialized
        {
            public int number = 5;
            public string text = "preset";
            public List<int> values = new List<int> { 1, 2 };
        }

        [Serializable]
        public class NoDefaultConstructor
        {
            public int value;

            public NoDefaultConstructor(int value)
            {
                this.value = value;
            }
        }

        [Serializable]
        public class HeaderHost
        {
            [Header("Inner Header")] public int first;
            public int second;
        }

        [Serializable]
        public class HiddenHeaderHost
        {
            public bool hide = true;
            [Header("Hidden Composite Header")] [HideIf(nameof(hide))] public int hidden;
            public int shown;
        }

        [Serializable]
        public class SearchRow
        {
            public string Name;
            public Row child = new Row();
        }

        [Serializable]
        public class AssetRow
        {
            [AssetSelector] public Material material;
        }

        // Has an IMGUI Unity PropertyDrawer.
        [Serializable]
        public class UnityDrawn
        {
            public int value;
        }

        // Has a value drawer that rewrites the path while drawing, the way a project drawer repairs a stale value.
        [Serializable]
        public struct Healed
        {
            public string path;
        }

        public bool flag;
        public bool hideFlagged = true;
        public bool enableFlag;

        // Q01 Order
        public int derivedFirst;
        [ShowInInspector] private int DerivedProperty => derivedFirst;
        public int derivedSecond;
        [PropertyOrder(1)] public int tieField;
        [ShowInInspector, PropertyOrder(1)] private int TieProperty => tieField;

        // Q02 Q03 Clamping
        [MinValue(0)] public float belowMin = -5f;
        [MaxValue(10)] public int aboveMax = 20;
        public float lowBound = 5f;
        public float highBound = 1f;
        [MinValue("@lowBound"), MaxValue("@highBound")] public float crossed = 3f;
        [MinMaxSlider(0f, 1f, true)] public Vector2 sliderOutOfRange = new Vector2(-0.5f, 1.5f);

        // Q04 Truthiness
        public Kind enumCondition;
        public string stringCondition;
        public ScriptableObject objectCondition;
        [ShowIf(nameof(enumCondition))] public int shownByEnum;
        [ShowIf(nameof(stringCondition))] public int shownByString;
        [ShowIf(nameof(objectCondition))] public int shownByObject;
        [ShowIf(nameof(flag), false)] public int shownByFlagFalse;
        [HideIf(nameof(enumCondition))] public int hiddenByEnum;
        [HideIf(nameof(stringCondition))] public int hiddenByString;
        [HideIf(nameof(flag), false)] public int hiddenByFlagFalse;

        // Q05 Messages
        [Header("Header Above Message")] [Required] public GameObject requiredUnderHeader;
        [Title("Title Above Message")] [Required] public GameObject requiredUnderTitle;
        [Space(24)] [Required] public GameObject requiredUnderSpace;
        [InfoBox("Info box declared first.")] [ValidateInput(nameof(AlwaysFalse), "Validate input declared second.")] [MinValue(10)] public int messageOrder;
        [Required] [InfoBox("Info box declared after Required.")] public GameObject requiredThenInfo;
        [Required] public string requiredString;
        [ValidateInput(nameof(AlwaysFalse))] public int validateDefaultText;
        [ValidateInput(nameof(AlwaysFalse), "Warning severity.", InfoMessageType.Warning)] public int validateWarning;
        [ValidateInput(nameof(AlwaysFalse), "Info severity.", InfoMessageType.Info)] public int validateInfo;
        [ValidateInput(nameof(AlwaysFalse), "None severity.", InfoMessageType.None)] public int validateNone;
        [InfoBox("Warning box.", InfoMessageType.Warning)] public int infoWarning;
        [InfoBox("Error box.", InfoMessageType.Error)] public int infoError;
        [InfoBox("None box.", InfoMessageType.None)] public int infoNone;
        [MinValue(0)] public Vector4 vectorBelowMin = new Vector4(-1f, 2f, -3f, 4f);
        [MaxValue(1)] public Vector4 vectorAboveMax = new Vector4(2f, 0f, 3f, 0f);
        [AssetsOnly] public GameObject assetsOnlyTarget;
        [Header("Header Above Suffix")] [SuffixLabel("m", true)] public float overlaySuffixUnderHeader;
        [Header("Header Above Drawer Leaf")] [InfoBox("Message on a drawer-backed leaf.")] [ValidateInput(nameof(AlwaysFalseDrawn), "Invalid drawer-backed value.")] public UnityDrawn drawnLeaf = new UnityDrawn();

        // Q06 Validation Binding
        [ValidateInput(nameof(IsPositiveResources), "Resources must be positive.")] public int namedParameter;
        [ValidateInput(nameof(IsPositive), "Must be positive on every target.")] public int perTarget = 1;

        // Q07 Q08 Inert And Renamed
        [field: SerializeField] [HideIf(nameof(flag))] public int AutoHidden { get; private set; }
        [InspectorName("Renamed Field")] public int inspectorNamed;

        // Q10 Q11 Element Drawing
        [InlineProperty] public Row[] inlineArray = { new Row { Name = "first" }, new Row { Name = "second" } };
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden), ListDrawerSettings(ListElementLabelName = "Id")] public QuetzBehaviourElement[] hiddenEditorsWithLabel = Array.Empty<QuetzBehaviourElement>();
        public Row[] complexWithoutLabel = { new Row(), new Row() };
        public Pair[] structsWithoutLabel = { new Pair(), new Pair() };

        // Q13 Q14 Adding
        public int[] addInt = Array.Empty<int>();
        public Kind[] addEnum = Array.Empty<Kind>();
        public string[] addString = Array.Empty<string>();
        public Pair[] addStruct = Array.Empty<Pair>();
        public Initialized[] addInitialized = Array.Empty<Initialized>();
        public NoDefaultConstructor[] addNoDefaultConstructor = Array.Empty<NoDefaultConstructor>();
        public GameObject[] addObject = Array.Empty<GameObject>();
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden)] public QuetzBehaviourElement[] addHiddenEditor = Array.Empty<QuetzBehaviourElement>();
        [SerializeReference] public List<IShape> addManaged = new List<IShape>();
        [ListDrawerSettings(CustomAddFunction = nameof(CreateCountedRow))] public List<Row> customAddReturning = new List<Row>();
        [SerializeReference, ListDrawerSettings(AddCopiesLastElement = true)] public List<IShape> copiesManaged = new List<IShape> { new Square() };

        // Q15 Callbacks
        [OnValueChanged(nameof(OnPlainChanged))] public int watched;
        [OnValueChanged(nameof(OnUndoInvoked), InvokeOnUndoRedo = true)] public int watchedOnUndo;
        [OnValueChanged(nameof(OnUndoNotInvoked), InvokeOnUndoRedo = false)] public int watchedNotOnUndo;
        [OnValueChanged(nameof(OnRowsChanged), true)] public List<Row> watchedRows = new List<Row> { new Row { Name = "a" }, new Row { Name = "b" } };
        [OnValueChanged(nameof(OnRowsShallow))] public List<Row> watchedRowsShallow = new List<Row> { new Row { Name = "a" }, new Row { Name = "b" } };
        [OnValueChanged(nameof(OnInlineChanged), true), InlineEditor] public QuetzBehaviourElement[] watchedInline = Array.Empty<QuetzBehaviourElement>();

        // Q16 Layout
        [HorizontalGroup("Auto")] public int autoLeft;
        [HorizontalGroup("Auto")] public string autoRightWithALongerLabel;
        public NarrowRow[] narrowRows = { new NarrowRow(), new NarrowRow() };
        public GroupedHost groupedHost = new GroupedHost();

        // Q17 Q18 Dropdowns And Selectors
        [ValueDropdown(nameof(GetSprites))] public Sprite spriteDropdown;
        [ShowInInspector, ValueDropdown(nameof(GetShapeTypes))] private Type ShapeType { get; set; }
        [ValueDropdown(nameof(GetCountedItems))] public int countedDropdown;
        [ShowInInspector, AssetSelector(FlattenTreeView = true)] private IQuetzBehaviourAsset InterfaceAsset { get; set; }
        public AssetRow[] assetRows = { new AssetRow(), new AssetRow() };

        // Q19 Q36 Objects
        [PreviewField(ObjectFieldAlignment.Left)] public Sprite previewSprite;
        [PreviewField(ObjectFieldAlignment.Left)] public Material previewMaterial;
        [PreviewField(ObjectFieldAlignment.Left)] public GameObject previewPrefab;
        public GameObject plainObject;
        public Sprite plainSprite;
        public Texture2D plainTexture;
        public Material plainMaterial;
        public QuetzBehaviourElement plainScriptable;

        // Q20 Enums
        [EnumToggleButtons] public Composite compositeToggles = Composite.AB;
        [EnumToggleButtons] public NamedKind namedToggles;
        public NamedKind namedPopup;
        public Composite compositePopup = Composite.AB;

        // Q23 Q24 Q25 Q28 Values (Q26 has its own fixture: its field breaks Odin's layout of the whole object)
        [SerializeReference] public IShape unmarked = new Unmarked();
        public Quaternion rotation = Quaternion.Euler(10f, 20f, 30f);
        [DelayedProperty, OnValueChanged(nameof(OnDelayedChanged))] public string delayedText;
        [DelayedProperty, OnValueChanged(nameof(OnDelayedChanged))] public int delayedNumber;
        public Healed healed = new Healed { path = "Folder\\Item" };

        // Q27 Q29 Decorators
        [Title("Title On Member")] [Header("Header On Member")] public int titleAndHeader;
        [Header("Header Before Title")] [Title("Title After Header")] public int headerAndTitle;
        [Title("Title With Subtitle", "Subtitle")] public int titleWithSubtitle;
        [InlineProperty] public HeaderHost headerInInlineHost = new HeaderHost();
        [HorizontalGroup("Columns")] [VerticalGroup("Columns/Left")] [Header("Hidden Column Header")] [HideIf(nameof(hideFlagged))] public int hiddenInColumn;
        [VerticalGroup("Columns/Right")] [Header("Shown Column Header")] public int shownInColumn;
        [Header("Hidden Root Header")] [HideIf(nameof(hideFlagged))] public int hiddenAtRoot;
        public HiddenHeaderHost hiddenInComposite = new HiddenHeaderHost();

        // Q32 Searching
        [Searchable] public List<SearchRow> searchRows = new List<SearchRow> { new SearchRow { Name = "apple", child = new Row { Name = "kiwi" } }, new SearchRow { Name = "pear", child = new Row { Name = "plum" } } };
        [Searchable, ListDrawerSettings(ListElementLabelName = "Name")] public List<SearchRow> searchLabelled = new List<SearchRow> { new SearchRow { Name = "apple" }, new SearchRow { Name = "pear" } };
        [Searchable, InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden), ListDrawerSettings(ListElementLabelName = "Id")] public List<QuetzBehaviourElement> searchElements = new List<QuetzBehaviourElement>();

        // Q34 Multi-Selection
        [ShowIf(nameof(flag))] public int shownForSomeTargets;
        [SerializeReference] public IShape mixedManaged = new Circle();
        public List<int> mixedSizes = new List<int> { 1 };

        // Q35 Foldouts When Disabled
        [ReadOnly] public Row readOnlyComposite = new Row();
        [ReadOnly, SerializeReference] public IShape readOnlyManaged = new Circle();
        [ReadOnly, InlineEditor] public QuetzBehaviourElement readOnlyInline;
        [ReadOnly] public Row[] readOnlyRows = { new Row() };
        [DisableIf(nameof(hideFlagged))] public Row disabledComposite = new Row();
        [DisableIf(nameof(hideFlagged))] public Row[] disabledRows = { new Row() };
        [EnableIf(nameof(enableFlag))] public Row notEnabledComposite = new Row();
        [EnableIf(nameof(enableFlag)), SerializeReference] public IShape notEnabledManaged = new Circle();

        // Q37 Type Selector
        [SerializeReference] public IShape polymorphic;
        [SerializeReference] public AbstractShape polymorphicAbstractBase;
        [SerializeReference] public Circle polymorphicConcreteBase;

        [Button]
        private void DerivedButton()
        {
            Calls.Add(name + ":DerivedButton");
        }

        [Button, PropertyOrder(1)]
        private void TieButton()
        {
            Calls.Add(name + ":TieButton");
        }

        [Button]
        private void PerTargetButton()
        {
            Calls.Add(name + ":PerTargetButton");
        }

        private static bool AlwaysFalse(int value)
        {
            return false;
        }

        private static bool AlwaysFalseDrawn(UnityDrawn value)
        {
            return false;
        }

        private bool IsPositiveResources(int resources)
        {
            Calls.Add(name + ":IsPositiveResources");
            return resources > 0;
        }

        private bool IsPositive(int value)
        {
            Calls.Add(name + ":IsPositive");
            return value > 0;
        }

        private Row CreateCountedRow()
        {
            Calls.Add(name + ":CreateCountedRow");
            return new Row { Name = "created" };
        }

        private void OnPlainChanged()
        {
            Calls.Add(name + ":OnPlainChanged");
        }

        private void OnUndoInvoked()
        {
            Calls.Add(name + ":OnUndoInvoked");
        }

        private void OnUndoNotInvoked()
        {
            Calls.Add(name + ":OnUndoNotInvoked");
        }

        private void OnRowsChanged()
        {
            Calls.Add(name + ":OnRowsChanged");
        }

        private void OnRowsShallow()
        {
            Calls.Add(name + ":OnRowsShallow");
        }

        private void OnInlineChanged()
        {
            Calls.Add(name + ":OnInlineChanged");
        }

        private void OnDelayedChanged()
        {
            Calls.Add(name + ":OnDelayedChanged");
        }

        private static IEnumerable GetSprites()
        {
            return Resources.FindObjectsOfTypeAll<Sprite>().Take(5).ToArray();
        }

        private static IEnumerable<Type> GetShapeTypes()
        {
            yield return typeof(Circle);
            yield return typeof(Square);
        }

        private static IEnumerable<int> GetCountedItems()
        {
            return Enumerable.Range(0, DropdownItemCount);
        }
    }
}