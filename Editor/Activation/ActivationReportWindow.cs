using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>
    /// Tools > Quetz > Activation Report: which MonoBehaviour and ScriptableObject types Quetz activates and draws, the editor Unity
    /// picks for each, the Quetz attributes that change nothing, and the members under a documented departure from Odin. One scan
    /// fills it, under a progress bar, and stays until Refresh or a domain reload. A click on a row selects its script asset.
    /// </summary>
    internal sealed class ActivationReportWindow : EditorWindow
    {
        private const string MenuPath = "Tools/Quetz/Activation Report";
        private const string WindowTitle = "Quetz Activation";
        private const float DetailsHeight = 120f;
        private const float ActivatedWidth = 70f;
        private const float InertWidth = 48f;
        private const float DeparturesWidth = 104f;
        private const float Indent = 16f;
        private const float ScrollbarWidth = 14f;
        private const int AllMode = 0;
        private const int ActivatedMode = 1;
        private const int NotActivatedMode = 2;
        private const int InertMode = 3;
        private const int DeparturesMode = 4;

        private static readonly string[] modeNames = { "All", "Activated", "Not activated", "Inert", "Departures" };
        private static readonly Color selectedColor = new Color(0.24f, 0.49f, 0.91f, 0.35f);
        private static readonly Color stripeColor = new Color(0.5f, 0.5f, 0.5f, 0.07f);
        private static readonly Color separatorColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);

        // Holds Type and MonoScript references, so it lives for one domain; after a reload the window asks for a new scan.
        private static ActivationReport report;

        private readonly List<Line> lines = new List<Line>();
        private readonly List<ActivationReportMember> matching = new List<ActivationReportMember>();
        private readonly HashSet<Type> toggled = new HashSet<Type>();
        private readonly GUIContent cell = new GUIContent();

        [SerializeField] private int mode;
        [SerializeField] private string search = string.Empty;

        private ActivationReport linesReport;
        private bool linesDirty = true;
        private ActivationReport labelsReport;
        private string[] modeLabels = modeNames;
        private SearchField searchField;
        private Vector2 scroll;
        private Vector2 detailsScroll;
        private ActivationReportType selectedType;
        private ActivationReportMember selectedMember;
        private string status;
        private bool scanScheduled;
        private GUIStyle cellStyle;
        private GUIStyle headerStyle;

        [MenuItem(MenuPath)]
        private static void Open()
        {
            ActivationReportWindow window = GetWindow<ActivationReportWindow>();
            window.titleContent = new GUIContent(WindowTitle);
            window.minSize = new Vector2(760f, 380f);
            window.Show();
            if (report == null)
            {
                window.ScheduleScan();
            }
        }

        private void OnEnable()
        {
            titleContent = new GUIContent(WindowTitle);
            linesDirty = true;
        }

        private void ScheduleScan()
        {
            if (scanScheduled)
            {
                return;
            }

            scanScheduled = true;
            EditorApplication.delayCall += RunScan;
        }

        // Runs from a delayed call: a modal progress bar inside OnGUI would break the layout of the event that started it.
        private void RunScan()
        {
            if (this == null)
            {
                return;
            }

            scanScheduled = false;
            ActivationReport built = ActivationReportBuilder.Build();
            if (built == null)
            {
                status = report == null ? "Scan cancelled." : "Scan cancelled; the previous report is kept.";
            }
            else
            {
                report = built;
                status = null;
                selectedType = null;
                selectedMember = null;
                toggled.Clear();
            }

            linesDirty = true;
            Repaint();
        }

        private void Export()
        {
            if (this == null || report == null)
            {
                return;
            }

            string folder = Path.GetDirectoryName(Application.dataPath);
            string path = EditorUtility.SaveFilePanel("Export Activation Report", folder, "ActivationReport.md", "md");
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                File.WriteAllText(path, ActivationReportMarkdown.Build(report), new UTF8Encoding(false));
                status = "Exported to " + path + ". Paste its tables into the project's DesignerChanges.md.";
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is NotSupportedException)
            {
                status = "Could not write " + path + ": " + exception.Message;
            }

            Repaint();
        }

        private void OnGUI()
        {
            EnsureStyles();
            DrawToolbar();
            DrawNotes();
            if (report == null)
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label(scanScheduled ? "Scanning..." : "Press Refresh to scan the project's MonoBehaviour and ScriptableObject types.",
                    EditorStyles.centeredGreyMiniLabel);
                GUILayout.FlexibleSpace();
                return;
            }

            RebuildLines();
            DrawSummary();
            DrawHeader();
            DrawList();
            DrawDetails();
        }

        private void EnsureStyles()
        {
            if (cellStyle != null)
            {
                return;
            }

            cellStyle = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft, wordWrap = false };
            headerStyle = new GUIStyle(EditorStyles.miniBoldLabel) { clipping = TextClipping.Clip, alignment = TextAnchor.MiddleLeft };
        }

        private void DrawToolbar()
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(scanScheduled))
                {
                    if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(60f)))
                    {
                        ScheduleScan();
                    }
                }

                using (new EditorGUI.DisabledScope(report == null))
                {
                    int newMode = GUILayout.Toolbar(mode, ModeLabels(), EditorStyles.toolbarButton);
                    if (newMode != mode)
                    {
                        mode = newMode;
                        toggled.Clear();
                        linesDirty = true;
                    }
                }

                GUILayout.FlexibleSpace();
                searchField = searchField ?? new SearchField();
                string newSearch = searchField.OnToolbarGUI(search, GUILayout.MinWidth(120f), GUILayout.MaxWidth(280f)) ?? string.Empty;
                if (!string.Equals(newSearch, search, StringComparison.Ordinal))
                {
                    search = newSearch;
                    linesDirty = true;
                }

                using (new EditorGUI.DisabledScope(report == null))
                {
                    if (GUILayout.Button("Export Markdown...", EditorStyles.toolbarButton, GUILayout.Width(120f)))
                    {
                        // Delayed for the same reason as the scan: the save panel is modal.
                        EditorApplication.delayCall += Export;
                    }
                }
            }
        }

        private string[] ModeLabels()
        {
            if (report == null)
            {
                return modeNames;
            }

            if (labelsReport != report)
            {
                labelsReport = report;
                int total = report.Types.Count;
                modeLabels = new[]
                {
                    modeNames[AllMode] + " " + Number(total), modeNames[ActivatedMode] + " " + Number(report.Activated),
                    modeNames[NotActivatedMode] + " " + Number(total - report.Activated), modeNames[InertMode] + " " + Number(report.TypesWithInert),
                    modeNames[DeparturesMode] + " " + Number(report.TypesWithDepartures)
                };
            }

            return modeLabels;
        }

        private void DrawNotes()
        {
            if (ActivationReportBuilder.OdinInstalled)
            {
                EditorGUILayout.HelpBox("Odin Inspector is installed (ODIN_INSPECTOR is defined), so Quetz is not active yet and draws nothing. The report " +
                    "shows what Quetz will draw once the migration removes Odin: Odin's editors count as Quetz's fallback, and Quetz sees only the " +
                    "attributes that code transfer has moved to Quetz.", MessageType.Info);
            }

            if (ActivationReportBuilder.FallbackDisabled)
            {
                EditorGUILayout.HelpBox("QUETZ_DISABLE_FALLBACK_EDITOR is defined: Quetz's fallback editors are off, so Quetz draws only types whose " +
                    "editor derives from QuetzEditor.", MessageType.Warning);
            }

            if (status != null)
            {
                EditorGUILayout.HelpBox(status, MessageType.None);
            }
        }

        private void DrawSummary()
        {
            int total = report.Types.Count;
            string text = string.Format(CultureInfo.InvariantCulture,
                "{0} types, {1} activated, {2} drawn by Quetz, {3} not. {4} members with inert attributes in {5} types; {6} members under a departure in " +
                "{7} types. Scanned at {8:HH:mm:ss} in {9:0.0} s.", total, report.Activated, report.Drawn, total - report.Drawn, report.InertMembers,
                report.TypesWithInert, report.DepartureMembers, report.TypesWithDepartures, report.ScannedAt, report.Seconds);
            if (report.Unreadable > 0)
            {
                text += " " + Number(report.Unreadable) + " types could not be read.";
            }

            GUILayout.Label(text, EditorStyles.wordWrappedMiniLabel);
        }

        private void DrawHeader()
        {
            Rect rect = GUILayoutUtility.GetRect(10f, LineHeight, GUILayout.ExpandWidth(true));
            Columns columns = Columns.Of(rect.x, rect.width - ScrollbarWidth);
            Label(new Rect(columns.Type + Indent, rect.y, columns.TypeWidth - Indent, rect.height), "Type / member", null, headerStyle);
            Label(new Rect(columns.Activated, rect.y, ActivatedWidth, rect.height), "Activated", null, headerStyle);
            Label(new Rect(columns.Editor, rect.y, columns.EditorWidth, rect.height), "Editor Unity picks / attributes", null, headerStyle);
            Label(new Rect(columns.Drawn, rect.y, columns.DrawnWidth, rect.height), "Quetz draws", null, headerStyle);
            Label(new Rect(columns.Inert, rect.y, InertWidth, rect.height), "Inert", null, headerStyle);
            Label(new Rect(columns.Departures, rect.y, DeparturesWidth, rect.height), "Departures", null, headerStyle);
        }

        private void DrawList()
        {
            Rect area = GUILayoutUtility.GetRect(10f, 10f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (lines.Count == 0)
            {
                GUI.Label(area, "Nothing matches the filter and the search.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            float lineHeight = LineHeight;
            float contentHeight = lines.Count * lineHeight;
            // The scrollbar's room is kept whether it shows or not, so the rows stay under the header.
            Rect view = new Rect(0f, 0f, Mathf.Max(0f, area.width - ScrollbarWidth), contentHeight);
            scroll = GUI.BeginScrollView(area, scroll, view);
            Columns columns = Columns.Of(0f, view.width);
            int first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / lineHeight));
            int last = Mathf.Min(lines.Count - 1, Mathf.CeilToInt((scroll.y + area.height) / lineHeight));
            for (int i = first; i <= last; i++)
            {
                DrawLine(i, new Rect(0f, i * lineHeight, view.width, lineHeight), columns);
            }

            GUI.EndScrollView();
        }

        private void DrawLine(int index, Rect rect, Columns columns)
        {
            Line line = lines[index];
            Event current = Event.current;
            if (current.type == EventType.Repaint)
            {
                bool selected = line.Member != null ? line.Member == selectedMember : line.Type == selectedType && selectedMember == null;
                if (selected)
                {
                    EditorGUI.DrawRect(rect, selectedColor);
                }
                else if (index % 2 == 1)
                {
                    EditorGUI.DrawRect(rect, stripeColor);
                }
            }

            if (line.Member == null)
            {
                DrawTypeLine(rect, line, columns);
            }
            else
            {
                DrawMemberLine(rect, line.Member, columns);
            }

            if (current.type == EventType.MouseDown && current.button == 0 && rect.Contains(current.mousePosition))
            {
                Click(line, rect, current);
                current.Use();
            }
        }

        private void DrawTypeLine(Rect rect, Line line, Columns columns)
        {
            ActivationReportType type = line.Type;
            if (line.HasMembers && Event.current.type == EventType.Repaint)
            {
                EditorStyles.foldout.Draw(new Rect(rect.x + 2f, rect.y, Indent, rect.height), false, false, line.Expanded, false);
            }

            string drawn = type.Error != null ? "unreadable: " + type.Error : type.Drawn ? "yes" : "no: " + type.NotDrawnReason;
            Label(new Rect(columns.Type + Indent, rect.y, columns.TypeWidth - Indent, rect.height), type.Name, type.ScriptPath ?? type.Name, cellStyle);
            Label(new Rect(columns.Activated, rect.y, ActivatedWidth, rect.height), type.Activated ? "yes" : "no", type.Reason, cellStyle);
            Label(new Rect(columns.Editor, rect.y, columns.EditorWidth, rect.height), type.Editor, type.Editor, cellStyle);
            Label(new Rect(columns.Drawn, rect.y, columns.DrawnWidth, rect.height), drawn, drawn, cellStyle);
            Label(new Rect(columns.Inert, rect.y, InertWidth, rect.height), type.InertCount > 0 ? Number(type.InertCount) : string.Empty, null, cellStyle);
            Label(new Rect(columns.Departures, rect.y, DeparturesWidth, rect.height), type.DepartureCount > 0 ? Number(type.DepartureCount) : string.Empty, null,
                cellStyle);
        }

        private void DrawMemberLine(Rect rect, ActivationReportMember member, Columns columns)
        {
            string state = member.IsInert ? "inert: " + member.InertReason : "drawn";
            float x = columns.Type + Indent * 2f;
            Label(new Rect(x, rect.y, columns.Activated - x, rect.height), member.Path, member.Path, cellStyle);
            Label(new Rect(columns.Activated, rect.y, columns.Drawn - columns.Activated, rect.height), member.Attributes, member.Attributes, cellStyle);
            Label(new Rect(columns.Drawn, rect.y, columns.DrawnWidth, rect.height), state, state, cellStyle);
            Label(new Rect(columns.Inert, rect.y, InertWidth + DeparturesWidth, rect.height), member.DepartureIds ?? string.Empty, member.DepartureText, cellStyle);
        }

        private void Label(Rect rect, string text, string tooltip, GUIStyle style)
        {
            cell.text = text ?? string.Empty;
            cell.tooltip = tooltip;
            GUI.Label(rect, cell, style);
        }

        private void Click(Line line, Rect rect, Event current)
        {
            if (line.Member == null && line.HasMembers && current.mousePosition.x < rect.x + Indent + 2f)
            {
                Toggle(line.Type);
                return;
            }

            selectedType = line.Type;
            selectedMember = line.Member;
            MonoScript script = line.Type.Script;
            if (script != null)
            {
                Selection.activeObject = script;
                EditorGUIUtility.PingObject(script);
                if (current.clickCount == 2)
                {
                    AssetDatabase.OpenAsset(script);
                }
            }
            else if (current.clickCount == 2 && line.Member == null && line.HasMembers)
            {
                Toggle(line.Type);
            }

            Repaint();
        }

        private void Toggle(ActivationReportType type)
        {
            if (!toggled.Remove(type.Type))
            {
                toggled.Add(type.Type);
            }

            linesDirty = true;
            Repaint();
        }

        private void DrawDetails()
        {
            Rect separator = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(separator, separatorColor);
            detailsScroll = EditorGUILayout.BeginScrollView(detailsScroll, GUILayout.Height(DetailsHeight));
            if (selectedType == null)
            {
                GUILayout.Label("Select a row to see its details; the click also selects its script asset, a double click opens it. The arrow of a type " +
                    "shows its members.", EditorStyles.wordWrappedMiniLabel);
            }
            else
            {
                string text = Details(selectedType, selectedMember);
                float height = EditorStyles.wordWrappedLabel.CalcHeight(new GUIContent(text), Mathf.Max(100f, position.width - 24f));
                EditorGUILayout.SelectableLabel(text, EditorStyles.wordWrappedLabel, GUILayout.Height(height));
            }

            EditorGUILayout.EndScrollView();
        }

        private static string Details(ActivationReportType type, ActivationReportMember member)
        {
            StringBuilder text = new StringBuilder();
            text.Append(type.Name).Append(" (").Append(type.Kind).Append(type.IsProjectCode ? ", project code" : ", package").Append(")\n");
            text.Append("Script: ").Append(type.ScriptPath ?? "no script asset found").Append('\n');
            text.Append("Activated: ").Append(type.Activated ? "yes, " : "no, ").Append(type.Reason).Append('\n');
            text.Append("Editor Unity picks: ").Append(type.Editor).Append('\n');
            text.Append("Quetz draws it: ").Append(type.Drawn ? "yes" : "no, " + type.NotDrawnReason);
            if (type.Error != null)
            {
                text.Append("\nCould not be read: ").Append(type.Error);
            }

            if (member != null)
            {
                text.Append("\n\nMember: ").Append(member.Path).Append('\n');
                text.Append("Attributes: ").Append(member.Attributes).Append('\n');
                text.Append("Quetz draws it: ").Append(member.IsInert ? "no, " + member.InertReason : "yes");
                if (member.HasDepartures)
                {
                    text.Append("\nDepartures from Odin (Decisions.md):\n").Append(ActivationReportDepartures.Describe(member.Hits));
                }
            }

            return text.ToString();
        }

        private void RebuildLines()
        {
            if (!linesDirty && linesReport == report)
            {
                return;
            }

            linesDirty = false;
            linesReport = report;
            lines.Clear();
            string needle = (search ?? string.Empty).Trim().ToLowerInvariant();
            foreach (ActivationReportType type in report.Types)
            {
                if (!MatchesMode(type))
                {
                    continue;
                }

                bool typeMatches = needle.Length == 0 || type.SearchText.Contains(needle);
                matching.Clear();
                foreach (ActivationReportMember member in type.Members)
                {
                    if (MatchesMode(member) && (typeMatches || member.SearchText.Contains(needle)))
                    {
                        matching.Add(member);
                    }
                }

                if (!typeMatches && matching.Count == 0)
                {
                    continue;
                }

                bool openByDefault = mode == InertMode || mode == DeparturesMode || !typeMatches;
                bool expanded = matching.Count > 0 && openByDefault != toggled.Contains(type.Type);
                lines.Add(new Line { Type = type, Expanded = expanded, HasMembers = matching.Count > 0 });
                if (!expanded)
                {
                    continue;
                }

                foreach (ActivationReportMember member in matching)
                {
                    lines.Add(new Line { Type = type, Member = member });
                }
            }
        }

        private bool MatchesMode(ActivationReportType type)
        {
            switch (mode)
            {
                case ActivatedMode:
                    return type.Activated;
                case NotActivatedMode:
                    return !type.Activated;
                case InertMode:
                    return type.InertCount > 0;
                case DeparturesMode:
                    return type.DepartureCount > 0;
                default:
                    return true;
            }
        }

        private bool MatchesMode(ActivationReportMember member)
        {
            switch (mode)
            {
                case InertMode:
                    return member.IsInert;
                case DeparturesMode:
                    return member.HasDepartures;
                default:
                    return true;
            }
        }

        private static float LineHeight => EditorGUIUtility.singleLineHeight + 2f;

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private struct Line
        {
            public ActivationReportType Type;
            public ActivationReportMember Member;
            public bool Expanded;
            public bool HasMembers;
        }

        /// <summary>Column positions: the type, editor and status columns share what the fixed columns leave.</summary>
        private struct Columns
        {
            public float Type;
            public float TypeWidth;
            public float Activated;
            public float Editor;
            public float EditorWidth;
            public float Drawn;
            public float DrawnWidth;
            public float Inert;
            public float Departures;

            public static Columns Of(float x, float width)
            {
                float flexible = Mathf.Max(240f, width - ActivatedWidth - InertWidth - DeparturesWidth);
                Columns columns = new Columns { Type = x, TypeWidth = flexible * 0.4f, EditorWidth = flexible * 0.3f };
                columns.DrawnWidth = flexible - columns.TypeWidth - columns.EditorWidth;
                columns.Activated = columns.Type + columns.TypeWidth;
                columns.Editor = columns.Activated + ActivatedWidth;
                columns.Drawn = columns.Editor + columns.EditorWidth;
                columns.Inert = columns.Drawn + columns.DrawnWidth;
                columns.Departures = columns.Inert + InertWidth;
                return columns;
            }
        }
    }
}