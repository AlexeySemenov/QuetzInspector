using System.Collections.Generic;
using PD.QuetzInspector.Editor.State;
using PD.QuetzInspector.Editor.Tree;
using PD.QuetzInspector.Editor.Values;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Drawing.Terminals
{
    /// <summary>
    /// A ButtonGroup (Decisions.md, K4): one zero-margin row as high as its tallest visible button (18, 31 Large), split into contiguous cells.
    /// Each visible button gets its label's width with the button style plus an equal share of what is left, x and width rounded half to even
    /// as GUILayout rounds (Odin's fixture dump: "Focus Previous" | "Focus Next" 225 | 203 on 6000.3, 226 | 202 on 2022.3, where the labels
    /// differ by 22.1 and 23 px). The cells are computed inside the row, so a pinned column keeps them. Each button keeps its own conditions,
    /// gets its cell, draw count and GUI.enabled on Repaint as vector components do, and a click goes to ButtonInvoker; a hidden button gets a
    /// zero rect. Messages are not drawn in a cell. A member that is not a button (a field or a subgroup the group's path also holds) is
    /// drawn after the row as an ordinary member, with its own decorators, messages and conditions; with no visible button there is no row.
    /// </summary>
    internal static class ButtonGroupDrawer
    {
        private static readonly List<QuetzProperty> visible = new List<QuetzProperty>();
        private static float[] widths = new float[4];

        public static void Draw(QuetzProperty group, GUIContent label)
        {
            IReadOnlyList<QuetzProperty> members = group.Children;
            bool repaint = Event.current.type == EventType.Repaint;
            float height = 0f;
            for (int i = 0; i < members.Count; i++)
            {
                QuetzProperty member = members[i];
                if (member.Kind != PropertyKind.Method)
                {
                    continue;
                }

                if (member.State.Visible)
                {
                    height = Mathf.Max(height, ButtonDrawer.Height(member));
                }
                else if (repaint)
                {
                    member.State.LastDrawnRect = default;
                    member.State.DrawCount++;
                }
            }

            if (height > 0f)
            {
                DrawRow(members, height, repaint);
            }

            // The row's buffers are free again, so a ButtonGroup among these members draws with them.
            DrawContext context = DrawContext.Current;
            if (context == null)
            {
                return;
            }

            for (int i = 0; i < members.Count && !context.Aborted; i++)
            {
                if (members[i].Kind != PropertyKind.Method)
                {
                    PropertyDrawing.Draw(members[i], context);
                }
            }
        }

        /// <summary>Whether the group draws its button row this frame: one of its buttons is visible.</summary>
        public static bool HasButtonRow(QuetzProperty group)
        {
            IReadOnlyList<QuetzProperty> members = group.Children;
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i].Kind == PropertyKind.Method && members[i].State.Visible)
                {
                    return true;
                }
            }

            return false;
        }

        private static void DrawRow(IReadOnlyList<QuetzProperty> members, float height, bool repaint)
        {
            Rect row = QuetzLayout.FlushRow(height);
            visible.Clear();
            for (int i = 0; i < members.Count; i++)
            {
                if (members[i].Kind == PropertyKind.Method && members[i].State.Visible)
                {
                    visible.Add(members[i]);
                }
            }

            int count = visible.Count;
            if (widths.Length < count)
            {
                widths = new float[count];
            }

            float contents = 0f;
            for (int i = 0; i < count; i++)
            {
                widths[i] = GUI.skin.button.CalcSize(visible[i].State.Label).x;
                contents += widths[i];
            }

            float share = (row.width - contents) / count;
            float x = row.x;
            for (int i = 0; i < count; i++)
            {
                QuetzProperty member = visible[i];
                float width = Mathf.Max(0f, widths[i] + share);
                Rect cell = new Rect(Mathf.Round(x), row.y, Mathf.Round(width), row.height);
                x += width;
                PropertyState state = member.State;
                using (new EnabledScope(state.OwnEnabled && state.Editable))
                {
                    if (repaint)
                    {
                        state.LastDrawnRect = FractionalLayout.Placed(cell);
                        state.DrawCount++;
                        state.GuiEnabled = GUI.enabled;
                    }

                    if (GUI.Button(cell, state.Label))
                    {
                        ButtonInvoker.Schedule(member);
                    }
                }
            }

            visible.Clear();
        }
    }
}