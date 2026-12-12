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
    // Phase 6: a type whose project editor (Editor/QuetzSingleEditorFixtureEditor.cs) has no CanEditMultipleObjects. Two assets of it
    // form the pair a person meets by selecting both.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Single Editor", fileName = "QuetzSingleEditorFixture")]
    public sealed class QuetzSingleEditorFixture : ScriptableObject
    {
        [Serializable]
        public struct Entry
        {
            public string key;
            public float weight;
        }

        [TableList] public List<Entry> entries = new List<Entry>();
        [MinValue(0)] public int count;
    }
}