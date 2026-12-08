#if ODIN_INSPECTOR
using Sirenix.OdinInspector.Editor;
#else
using PD.QuetzInspector.Editor;
#endif
using UnityEngine;

namespace PD.QuetzParityFixtures.Editor
{
    // Rewrites its value while drawing, the way a project drawer repairs a stale path: shows whether a plain view marks
    // the owner dirty (Decisions.md Q28).
#if ODIN_INSPECTOR
    public sealed class QuetzHealedDrawer : OdinValueDrawer<QuetzBehaviourFixture.Healed>
#else
    public sealed class QuetzHealedDrawer : QuetzValueDrawer<QuetzBehaviourFixture.Healed>
#endif
    {
        protected override void DrawPropertyLayout(GUIContent label)
        {
            QuetzBehaviourFixture.Healed value = ValueEntry.SmartValue;
            string normalized = value.path?.Replace('\\', '/');
            if (normalized != value.path)
            {
                value.path = normalized;
                ValueEntry.SmartValue = value;
            }

            CallNextDrawer(label);
        }
    }
}