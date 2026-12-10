using System;
using System.Collections.Generic;
using UnityEngine;

namespace PD.QuetzParityFixtures
{
    // A ScriptableObject with no inspector feature: neither inspector activates it, so it keeps Unity's own inspector.
    [CreateAssetMenu(menuName = "Quetz/Parity Fixtures/Plain", fileName = "QuetzPlainFixture")]
    public sealed class QuetzPlainFixture : ScriptableObject
    {
        [Serializable]
        public class Nested
        {
            public string label = "nested";
            public float weight = 1f;
        }

        public int number = 3;
        public List<string> names = new List<string> { "first", "second" };
        public Nested nested = new Nested();
    }
}