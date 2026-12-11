using System;
using System.Collections.Generic;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 4 list forms with elements: paging, element labels, custom add and remove, fixed, copied and coloured lists, attributes on
    // lists and on their elements, groups inside elements, the list form of the nested group row, rows taller than one line, element
    // callbacks, a pair whose shorter list is longer than a page, two empty arrays sharing one instance, and tables of a class and of a
    // struct with the same members. Callbacks append "<object name>:<callback>" to QuetzBehaviourFixture.Calls.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Lists", fileName = "QuetzListFixture")]
    public sealed class QuetzListFixture : ScriptableObject
    {
        [Serializable]
        public class Item
        {
            public string Id;
            [MinValue(0)] public int amount;
        }

        [Serializable]
        public class Step
        {
            public int cost;
            public float value;
        }

        [Serializable]
        public struct StepValue
        {
            public int cost;
            public float value;
        }

        [Serializable]
        public class Milestone
        {
            public int level;
            [ListDrawerSettings(ShowPaging = false, HideAddButton = true, HideRemoveButton = true, DraggableItems = false, ShowFoldout = false)]
            public Step[] steps = new Step[3];
        }

        [Serializable]
        public class Parameter
        {
            public string name;
            public int baseValue;
            [ListDrawerSettings(ShowPaging = false, AddCopiesLastElement = true, ShowIndexLabels = true)]
            public Milestone[] milestones = new Milestone[0];
        }

        [Serializable]
        public class Tier
        {
            public string name;
            [ListDrawerSettings(ShowPaging = false)] public QuetzGroupFixture.TierRow[] upgradeSteps = new QuetzGroupFixture.TierRow[0];
        }

        [Serializable]
        public class Duration
        {
            [HorizontalGroup, HideLabel, SuffixLabel("h", true)] public int hours;
            [HorizontalGroup, HideLabel, SuffixLabel("m", true)] public int minutes;
        }

        [Serializable]
        public class Spawn
        {
            public GameObject prefab;
            [MinValue(0)] public int weight = 1;
            public bool elite;
        }

        // The members of Spawn, as a struct: a table of each shows whether the row height depends on the element's kind.
        [Serializable]
        public struct SpawnValue
        {
            public GameObject prefab;
            [MinValue(0)] public int weight;
            public bool elite;
        }

        // An element type whose own member draws a message.
        [Serializable]
        public class Checked
        {
            [Required] public GameObject target;
            public int count;
        }

        // An element type whose first field carries a Header.
        [Serializable]
        public class Headed
        {
            [Header("Element Header")] public int first;
            public int second;
        }

        // A list with a Header as the first root block.
        [Header("First Block")] public int[] headedFirst = new int[0];

        public bool showRows = true;
        public bool lockRows;

        // Paging, element labels, custom add (void) and remove.
        [ListDrawerSettings(ListElementLabelName = "Id", DefaultExpandedState = true, CustomAddFunction = nameof(AddItem), CustomRemoveElementFunction = nameof(RemoveItem), NumberOfItemsPerPage = 10)]
        public Item[] pagedItems = new Item[0];
        [ListDrawerSettings(DefaultExpandedState = true)] public List<Item> overDefaultPage = new List<Item>();
        [ListDrawerSettings(ShowPaging = false)] public Item[] longUnpaged = new Item[0];

        // Each button setting alone, and a pair whose shorter list is longer than one page.
        [ListDrawerSettings(DraggableItems = false)] public int[] notDraggable = new int[0];
        [ListDrawerSettings(HideRemoveButton = true)] public int[] noRemoveButton = new int[0];
        public int[] longPair = new int[0];

        // Fixed, inline, coloured and copied lists.
        [ListDrawerSettings(ShowPaging = false, HideAddButton = true, HideRemoveButton = true, DraggableItems = false, ShowFoldout = false)]
        public Step[] fixedSteps = new Step[5];
        [Title("Segments")] [ListDrawerSettings(ShowIndexLabels = true, DefaultExpandedState = true, ShowPaging = false)] [InlineProperty]
        public Step[] inlineSegments = new Step[0];
        [ListDrawerSettings(ElementColor = nameof(GetTierColor))] public Tier[] colouredTiers = new Tier[0];
        [ListDrawerSettings(AddCopiesLastElement = true)] public Parameter[] parameters = new Parameter[0];

        // Groups inside elements, and the nested group row as a list of rows inside a list.
        public Tier[] tiers = new Tier[0];
        public Duration[] durations = new Duration[0];

        // Fixed-width controls before and after every element.
        [ListDrawerSettings(OnBeginListElementGUI = nameof(BeginRow), OnEndListElementGUI = nameof(EndRow))]
        public int[] elementCallbacks = new int[0];

        // Rows taller than one line, and element types with a message or a Header of their own.
        [PreviewField] public Texture2D[] previews = new Texture2D[0];
        [MultiLineProperty(3)] public string[] notes = new string[0];
        [TextArea(2, 4)] public string[] paragraphs = new string[0];
        public Checked[] checkedRows = new Checked[0];
        public Headed[] headedRows = new Headed[0];

        // Attributes on lists (applied to the list) and on their elements.
        [Header("List Header")] [Tooltip("A list tooltip.")] public int[] headed = new int[0];
        [Space] public int[] spaced = new int[0];
        [LabelText("Renamed List"), ValidateInput(nameof(HasItems), "Add at least one item.")] public List<Item> labelledValidated = new List<Item>();
        [ShowIf(nameof(showRows))] [InfoBox("A list message.")] public List<Step> shownWithInfo = new List<Step>();
        [DisableIf(nameof(lockRows))] public Step[] disabledWhenLocked = new Step[0];
        [AssetsOnly] public GameObject[] assetsOnlyObjects = new GameObject[0];
        [Required] public GameObject[] requiredElements = new GameObject[0];
        [MinValue(1)] public int[] minElements = new int[0];
        [DoNotDrawAsReference] public Item[] notAsReference = new Item[0];
        [OnValueChanged(nameof(OnStructChanged))] public StepValue watchedStruct;

        // Two empty arrays that share one instance, and an empty list that shares nothing.
        public int[] sharedEmptyA = Array.Empty<int>();
        public int[] sharedEmptyB = Array.Empty<int>();
        public List<int> emptyTwin = new List<int>();

        // Two object lists to drag between.
        public GameObject[] dragSource = new GameObject[0];
        public GameObject[] dragTarget = new GameObject[0];

        // Tables: a class and a struct with the same members, objects and strings.
        [TableList] public List<Spawn> spawns = new List<Spawn>();
        [TableList] public List<SpawnValue> spawnValues = new List<SpawnValue>();
        [TableList] public List<Material> materials = new List<Material>();
        [TableList] public List<string> keywords = new List<string>();

        private void AddItem()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":AddItem");
            Array.Resize(ref pagedItems, pagedItems.Length + 1);
            pagedItems[pagedItems.Length - 1] = new Item { Id = "Item_" + pagedItems.Length };
        }

        private void RemoveItem(Item item)
        {
            QuetzBehaviourFixture.Calls.Add(name + ":RemoveItem");
            List<Item> items = new List<Item>(pagedItems);
            items.Remove(item);
            pagedItems = items.ToArray();
        }

        private Color GetTierColor(int index)
        {
            return index % 2 == 0 ? new Color(0.3f, 0.5f, 0.3f) : new Color(0.5f, 0.3f, 0.3f);
        }

        private static bool HasItems(List<Item> value)
        {
            return value != null && value.Count > 0;
        }

        private void OnStructChanged()
        {
            QuetzBehaviourFixture.Calls.Add(name + ":OnStructChanged");
        }

        // A row group opened before the element and closed after it, with a fixed-width control on each side.
        private void BeginRow(int index)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("#", GUILayout.Width(24f));
        }

        private void EndRow(int index)
        {
            GUILayout.Label(string.Empty, GUILayout.Width(16f));
            GUILayout.EndHorizontal();
        }
    }
}