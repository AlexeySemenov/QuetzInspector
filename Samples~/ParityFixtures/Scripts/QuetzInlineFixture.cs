using System.Collections.Generic;
#if ODIN_INSPECTOR
using Sirenix.OdinInspector;
#else
using PD.QuetzInspector;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // Phase 4 inline editors: every object-field mode on a single member and in lists with element labels, expanded boxed and foldout
    // editors as a member and as rows, a searchable list of boxed editors, a null target and a null hidden row, a class-level
    // InlineEditor target holding a table, a target with its own custom editor, and targets that inline each other
    // (QuetzInlineTarget.next) for the recursion guard.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Inline", fileName = "QuetzInlineFixture")]
    public sealed class QuetzInlineFixture : ScriptableObject
    {
        [InlineEditor] public QuetzInlineTarget boxed;
        [InlineEditor] public QuetzInlineTarget boxedNull;
        [InlineEditor(InlineEditorObjectFieldModes.Foldout)] public QuetzInlineTarget foldoutCollapsed;
        [InlineEditor(Expanded = true, ObjectFieldMode = InlineEditorObjectFieldModes.Boxed)] public QuetzInlineTarget boxedExpanded;
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden)] public QuetzInlineTarget hidden;
        [InlineEditor, ListDrawerSettings(ListElementLabelName = "Id")] public List<QuetzInlineTarget> boxedList = new List<QuetzInlineTarget>();
        [InlineEditor(ObjectFieldMode = InlineEditorObjectFieldModes.Foldout, Expanded = false), ListDrawerSettings(ListElementLabelName = "Id")]
        public List<QuetzInlineTarget> foldoutList = new List<QuetzInlineTarget>();
        [InlineEditor(Expanded = true)] public List<QuetzInlineTarget> boxedExpandedRows = new List<QuetzInlineTarget>();
        [InlineEditor(InlineEditorObjectFieldModes.Foldout, Expanded = true)] public List<QuetzInlineTarget> foldoutExpandedRows = new List<QuetzInlineTarget>();
        [InlineEditor(InlineEditorObjectFieldModes.CompletelyHidden)] public QuetzInlineTarget[] hiddenRows = new QuetzInlineTarget[0];
        [Searchable, InlineEditor] public List<QuetzInlineTarget> searchableBoxed = new List<QuetzInlineTarget>();
        public QuetzTablePool pool;
        [InlineEditor] public QuetzCustomEditorTarget customEdited;
        public QuetzInlineTarget[] plainTargets = new QuetzInlineTarget[0];
    }
}