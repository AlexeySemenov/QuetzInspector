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
    // HideInPlayMode, HideInEditorMode, DisableInPlayMode and DisableInEditorMode on every kind of member: alone, together, beside the
    // named conditions and ReadOnly, under decorators and messages, on lists, composites, managed references, group members, table columns,
    // reflected properties and buttons, and on the declared type of a member. Beside a named condition the later attribute is the one whose
    // result Odin keeps (Decisions.md, D29), so the pairs stand in the order that gives both tools the same inspector.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Play Mode", fileName = "QuetzPlayModeFixture")]
    public sealed class QuetzPlayModeFixture : ScriptableObject
    {
        [Serializable]
        public class Stats
        {
            public int health = 10;
            [HideInPlayMode] public int editNote = 1;
            [HideInEditorMode] public int liveNote = 2;
            [DisableInPlayMode] public float speed = 1.5f;
        }

        [Serializable]
        [HideInEditorMode]
        public class LiveOnly
        {
            public int value = 3;
        }

        [Serializable]
        [DisableInEditorMode]
        public class LiveEdited
        {
            public int value = 4;
        }

        [Serializable]
        public class Row
        {
            public string id = "row";
            [HideInPlayMode] public int editColumn = 1;
            [HideInEditorMode] public int liveColumn = 2;
            [DisableInEditorMode] public int lockedColumn = 3;
        }

        public interface IRule
        {
        }

        [Serializable]
        public class CountRule : IRule
        {
            public int count = 1;
        }

        public int plain = 1;
        [HideInPlayMode] public int editOnly = 2;
        [HideInEditorMode] public int playOnly = 3;
        [DisableInPlayMode] public int lockedInPlay = 4;
        [DisableInEditorMode] public int lockedInEditor = 5;
        [HideInPlayMode] [HideInEditorMode] public int never = 6;
        [DisableInPlayMode] [DisableInEditorMode] public int alwaysLocked = 7;

        public bool condition = true;
        public bool negative;
        [ShowIf(nameof(condition))] [HideInPlayMode] public int editOnlyShown = 8;
        [HideInPlayMode] [ShowIf(nameof(negative))] public int editOnlyHidden = 9;
        [ShowIf(nameof(condition))] [HideInEditorMode] public int playOnlyShown = 10;
        [EnableIf(nameof(condition))] [DisableInPlayMode] public int lockedInPlayEnabled = 11;
        [EnableIf(nameof(condition))] [DisableInEditorMode] public int lockedInEditorEnabled = 12;
        [DisableInPlayMode] [DisableIf(nameof(condition))] public int lockedInPlayDisabled = 13;
        [DisableInPlayMode] [ReadOnly] public int lockedInPlayReadOnly = 14;

        [HideInPlayMode] [Title("Edit Mode Title")] [Header("Edit Mode Header")] [InfoBox("Shown in edit mode.")] public int editOnlyDecorated = 15;
        [HideInEditorMode] [Title("Play Mode Title")] [Header("Play Mode Header")] [InfoBox("Shown in play mode.")] public int playOnlyDecorated = 16;
        [DisableInPlayMode] [Title("Locked In Play Title")] [Header("Locked In Play Header")] [InfoBox("Locked in play mode.")] [Required]
        public GameObject lockedInPlayDecorated;
        [DisableInEditorMode] [Title("Locked In Editor Title")] [Header("Locked In Editor Header")] [InfoBox("Locked in edit mode.")] [Required]
        public GameObject lockedInEditorDecorated;

        [HideInPlayMode] public List<int> editOnlyList = new List<int> { 1, 2 };
        [HideInEditorMode] public List<int> playOnlyList = new List<int> { 3, 4 };
        [DisableInPlayMode] public List<int> lockedInPlayList = new List<int> { 5, 6 };
        [DisableInEditorMode] public List<int> lockedInEditorList = new List<int> { 7, 8 };
        [TableList] public List<Row> table = new List<Row> { new Row(), new Row() };

        [HideInPlayMode] public Stats editOnlyStats = new Stats();
        [HideInEditorMode] public Stats playOnlyStats = new Stats();
        [DisableInPlayMode] public Stats lockedInPlayStats = new Stats();
        [DisableInEditorMode] public Stats lockedInEditorStats = new Stats();
        [DisableInEditorMode] [InlineProperty] public Stats lockedInEditorInline = new Stats();
        [DisableInEditorMode] public Vector3 lockedInEditorVector = new Vector3(1f, 2f, 3f);
        public LiveOnly typeHidden = new LiveOnly();
        public LiveEdited typeLocked = new LiveEdited();
        public List<LiveEdited> typeLockedList = new List<LiveEdited> { new LiveEdited() };

        [HideInPlayMode] [SerializeReference] public IRule editOnlyRule = new CountRule();
        [HideInEditorMode] [SerializeReference] public IRule playOnlyRule = new CountRule();
        [DisableInPlayMode] [SerializeReference] public IRule lockedInPlayRule = new CountRule();
        [DisableInEditorMode] [SerializeReference] public IRule lockedInEditorRule = new CountRule();

        [HorizontalGroup("Row")] [HideInPlayMode] public int rowEditOnly = 1;
        [HorizontalGroup("Row")] [HideInEditorMode] public int rowPlayOnly = 2;
        [HorizontalGroup("Row")] public int rowAlways = 3;
        [BoxGroup("Edit Only Box")] [HideInPlayMode] public int boxEditOnly = 1;
        [BoxGroup("Play Only Box")] [HideInEditorMode] public int boxPlayOnly = 2;
        [BoxGroup("Locked Box")] [DisableInPlayMode] public int boxLockedInPlay = 3;
        [BoxGroup("Locked Box")] [DisableInEditorMode] public int boxLockedInEditor = 4;
        [HorizontalGroup("Columns")] [VerticalGroup("Columns/Edit Only")] [HideInPlayMode] public int columnEditOnly = 1;
        [VerticalGroup("Columns/Play Only")] [HideInEditorMode] public int columnPlayOnly = 2;
        [VerticalGroup("Columns/Always")] public int columnAlways = 3;
        [HideInPlayMode] [BoxGroup("Mixed Box")] public int boxMixedEditOnly = 5;
        [BoxGroup("Mixed Box")] public int boxMixedAlways = 6;

        [ShowInInspector] [HideInPlayMode] [PropertyTooltip("Lives only while the scene is edited.")]
        [field: NonSerialized]
        public bool Preview { get; set; }

        [ShowInInspector] [HideInEditorMode] public int LiveCount => plain * 2;

        [ShowInInspector] [DisableInPlayMode] public int LockedInPlayValue { get; set; } = 1;

        [ShowInInspector] [DisableInEditorMode] public int LockedInEditorValue { get; set; } = 2;

        [Button] [HideInPlayMode]
        private void EditOnlyAction()
        {
            plain++;
        }

        [Button] [HideInEditorMode]
        private void PlayOnlyAction()
        {
            plain++;
        }

        [Button] [DisableInPlayMode]
        private void LockedInPlayAction()
        {
            plain++;
        }

        [Button] [DisableInEditorMode]
        private void LockedInEditorAction()
        {
            plain++;
        }

        [ButtonGroup("Actions")] [HideInPlayMode]
        private void GroupedEditOnly()
        {
            plain++;
        }

        [ButtonGroup("Actions")] [HideInEditorMode]
        private void GroupedPlayOnly()
        {
            plain++;
        }

        [ButtonGroup("Actions")] [DisableInEditorMode]
        private void GroupedLockedInEditor()
        {
            plain++;
        }

        [ButtonGroup("Live Actions")] [HideInEditorMode]
        private void GroupedLive()
        {
            plain++;
        }
    }
}