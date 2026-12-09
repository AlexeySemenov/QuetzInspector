using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace PD.QuetzInspector.Migration.UI
{
    /// <summary>
    /// A filterable IMGUI list of findings: severity toggles with counts, a search field, and one row per finding with its icon,
    /// code, location and message. Clicking a row with a file opens it at the line in the external editor. Only the rows in view
    /// are drawn, so thousands of findings stay cheap.
    /// </summary>
    internal sealed class FindingsView
    {
        private const float RowHeight = 20f;
        private const float IconWidth = 20f;
        private const float CodeWidth = 64f;

        private readonly List<MigrationFinding> visible = new List<MigrationFinding>();
        private bool showErrors = true;
        private bool showWarnings = true;
        private bool showInfo = true;
        private string search = string.Empty;
        private Vector2 scroll;
        private IReadOnlyList<MigrationFinding> filteredSource;
        private int filteredCount = -1;
        private bool filterChanged = true;
        private GUIContent errorIcon;
        private GUIContent warningIcon;
        private GUIContent infoIcon;

        public void Draw(IReadOnlyList<MigrationFinding> findings, string projectRoot, float viewHeight)
        {
            findings ??= Array.Empty<MigrationFinding>();
            LoadIcons();
            int errors = 0;
            int warnings = 0;
            int infos = 0;
            foreach (MigrationFinding finding in findings)
            {
                if (finding.IsError)
                {
                    errors++;
                }
                else if (finding.IsWarning)
                {
                    warnings++;
                }
                else
                {
                    infos++;
                }
            }

            DrawToolbar(errors, warnings, infos);
            if (filterChanged || !ReferenceEquals(filteredSource, findings) || filteredCount != findings.Count)
            {
                Filter(findings);
            }

            if (visible.Count == 0)
            {
                EditorGUILayout.LabelField(findings.Count == 0 ? "No findings." : "No finding matches the filters.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.ExpandHeight(true));
            Rect area = GUILayoutUtility.GetRect(0f, visible.Count * RowHeight, GUILayout.ExpandWidth(true));
            int first = Mathf.Clamp(Mathf.FloorToInt(scroll.y / RowHeight), 0, visible.Count);
            int last = Mathf.Clamp(first + Mathf.CeilToInt(Mathf.Max(viewHeight, RowHeight) / RowHeight) + 2, 0, visible.Count);
            for (int i = first; i < last; i++)
            {
                DrawRow(new Rect(area.x, area.y + i * RowHeight, area.width, RowHeight), visible[i], i, projectRoot);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawToolbar(int errors, int warnings, int infos)
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            bool errorsNow = GUILayout.Toggle(showErrors, Count(errorIcon, errors), EditorStyles.toolbarButton, GUILayout.Width(60f));
            bool warningsNow = GUILayout.Toggle(showWarnings, Count(warningIcon, warnings), EditorStyles.toolbarButton, GUILayout.Width(60f));
            bool infoNow = GUILayout.Toggle(showInfo, Count(infoIcon, infos), EditorStyles.toolbarButton, GUILayout.Width(60f));
            GUILayout.FlexibleSpace();
            string searchNow = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(120f), GUILayout.MaxWidth(320f));
            EditorGUILayout.EndHorizontal();
            if (errorsNow != showErrors || warningsNow != showWarnings || infoNow != showInfo || !string.Equals(searchNow, search, StringComparison.Ordinal))
            {
                showErrors = errorsNow;
                showWarnings = warningsNow;
                showInfo = infoNow;
                search = searchNow ?? string.Empty;
                filterChanged = true;
            }
        }

        private void Filter(IReadOnlyList<MigrationFinding> findings)
        {
            visible.Clear();
            string needle = search.Trim();
            foreach (MigrationFinding finding in findings)
            {
                bool shown = finding.IsError ? showErrors : finding.IsWarning ? showWarnings : showInfo;
                if (shown && (needle.Length == 0 || Matches(finding, needle)))
                {
                    visible.Add(finding);
                }
            }

            filteredSource = findings;
            filteredCount = findings.Count;
            filterChanged = false;
        }

        private void DrawRow(Rect row, MigrationFinding finding, int index, string projectRoot)
        {
            Event current = Event.current;
            if (current.type == EventType.Repaint && index % 2 == 1)
            {
                EditorGUI.DrawRect(row, EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.03f) : new Color(0f, 0f, 0f, 0.04f));
            }

            GUIContent icon = finding.IsError ? errorIcon : finding.IsWarning ? warningIcon : infoIcon;
            GUI.Label(new Rect(row.x + 2f, row.y + 2f, IconWidth, RowHeight - 4f), icon);
            GUI.Label(new Rect(row.x + IconWidth + 4f, row.y, CodeWidth, RowHeight), finding.code, EditorStyles.label);
            float locationWidth = Mathf.Min(360f, row.width * 0.35f);
            Rect location = new Rect(row.x + IconWidth + CodeWidth + 8f, row.y, locationWidth, RowHeight);
            GUI.Label(location, new GUIContent(finding.Location, finding.Location), EditorStyles.label);
            Rect message = new Rect(location.xMax + 6f, row.y, Mathf.Max(0f, row.xMax - location.xMax - 8f), RowHeight);
            GUI.Label(message, new GUIContent(finding.message, finding.message), EditorStyles.label);
            if (current.type == EventType.MouseDown && current.button == 0 && row.Contains(current.mousePosition))
            {
                Open(finding, projectRoot);
                current.Use();
            }
        }

        private static void Open(MigrationFinding finding, string projectRoot)
        {
            if (string.IsNullOrEmpty(finding.path))
            {
                return;
            }

            string absolute = Path.IsPathRooted(finding.path) ? finding.path : MigrationPaths.ToAbsolute(projectRoot, finding.path);
            if (File.Exists(absolute))
            {
                InternalEditorUtility.OpenFileAtLineExternal(absolute, Mathf.Max(1, finding.line));
            }
        }

        private static bool Matches(MigrationFinding finding, string needle)
        {
            return Contains(finding.code, needle) || Contains(finding.path, needle) || Contains(finding.message, needle) || Contains(finding.category, needle);
        }

        private static bool Contains(string text, string needle)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static GUIContent Count(GUIContent icon, int count)
        {
            return new GUIContent(count.ToString(CultureInfo.InvariantCulture), icon.image);
        }

        private void LoadIcons()
        {
            if (errorIcon != null)
            {
                return;
            }

            errorIcon = EditorGUIUtility.IconContent("console.erroricon.sml");
            warningIcon = EditorGUIUtility.IconContent("console.warnicon.sml");
            infoIcon = EditorGUIUtility.IconContent("console.infoicon.sml");
        }
    }
}