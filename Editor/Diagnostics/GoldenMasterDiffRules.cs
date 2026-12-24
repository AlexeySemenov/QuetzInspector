using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>Whether an entry's type is drawn by the MonoBehaviour or the ScriptableObject fallback editor; Unknown accepts either.</summary>
    internal enum GoldenMasterHostKind
    {
        Unknown,
        MonoBehaviour,
        ScriptableObject
    }

    /// <summary>
    /// The fixed rules of the tolerant Odin-vs-Quetz compare (Documentation~/GoldenMaster.md): which fields and attributes are compared,
    /// which attributes Phase 3 draws, which of Odin's list menu items Quetz does not offer, how the editor names map, and the tree walks
    /// every pass comparison needs. Every rule here has a twin in the Python gate oracle, and the two must agree entry by entry.
    /// </summary>
    internal static class GoldenMasterDiffRules
    {
        public const string FixturePrefix = "PD.QuetzParityFixtures.";
        public const string OdinEditor = "Sirenix.OdinInspector.Editor.OdinEditor";
        public const string MonoBehaviourEditor = "PD.QuetzInspector.Editor.Editors.QuetzMonoBehaviourFallbackEditor";
        public const string ScriptableObjectEditor = "PD.QuetzInspector.Editor.Editors.QuetzScriptableObjectFallbackEditor";
        public const double Tolerance = 0.005;

        public const string RuleEditorMapping = "editorType mapping";
        public const string RuleExpandedWithoutChildren = "expanded without child records";
        public const string RuleExpandedComparedWithoutChildren = "expanded compared without child records";
        public const string RuleGroupLabel = "group label";
        public const string RuleButtonGroupShowInInspector = "ButtonGroup implied ShowInInspector";
        public const string RuleListMenus = "P4 list menu roles";
        public const string RuleListMenuItems = "list menu items dropped";

        /// <summary>The model fields compared exactly before phase 4, in report order.</summary>
        public static readonly string[] ModelFields =
        {
            "unityPath", "kind", "depth", "siblingIndex", "groupKind", "groupId", "valueType", "managedType", "label", "labelHidden", "visible",
            "valueState", "prefabOverride", "expanded"
        };

        /// <summary>Phase 4 adds the collection counts and the per-target fields; the derived list settings stay informational.</summary>
        public static readonly string[] PhaseFourModelFields =
        {
            "unityPath", "kind", "depth", "siblingIndex", "groupKind", "groupId", "valueType", "managedType", "label", "labelHidden", "visible",
            "valueState", "prefabOverride", "expanded", "listCount", "targetCounts", "targetManagedTypes"
        };

        // Odin's list menu items that Quetz does not offer (D7, D20), and Paste Element, which depends on clipboard state that neither dumper
        // fixes; compared without a trailing " (disabled)". "Change Type" is dropped only on a list header: an SR list's own header offers it
        // in Odin (D20), a row does not.
        private static readonly HashSet<string> DroppedListMenuItems = new HashSet<string>(StringComparer.Ordinal)
        {
            "Customize Type", "Open in new inspector", "Paste Element", "Normalize", "Zero", "One", "Right", "Left", "Up", "Down", "Forward", "Back"
        };

        private const string DroppedListMenuPrefix = "Resolve type conflict";
        private const string ChangeTypeItem = "Change Type";
        private const string MenuSeparator = "---";
        private const string DisabledSuffix = " (disabled)";

        private static readonly HashSet<string> CollectionKinds = new HashSet<string>
        {
            GoldenMasterKinds.List, GoldenMasterKinds.ManagedReference, GoldenMasterKinds.InlineEditor
        };

        // The 44 attributes of the package API plus Unity's field attributes; every other attribute name is ignored.
        private static readonly HashSet<string> ComparedAttributes = new HashSet<string>
        {
            "AssetSelector", "AssetsOnly", "BoxGroup", "Button", "ButtonGroup", "DelayedProperty", "DisableIf", "DisableInEditorMode",
            "DisableInPlayMode", "DoNotDrawAsReference", "EnableIf", "EnumToggleButtons", "HideIf", "HideInEditorMode", "HideInPlayMode",
            "HideLabel", "HideReferenceObjectPicker", "HorizontalGroup", "InfoBox", "InlineEditor", "InlineProperty", "LabelText", "LabelWidth",
            "ListDrawerSettings", "MaxValue", "MinMaxSlider", "MinValue", "MultiLineProperty", "OnValueChanged", "PreviewField", "PropertyOrder",
            "PropertyTooltip", "ReadOnly", "Required", "Searchable", "ShowIf", "ShowInInspector", "SuffixLabel", "TableList", "Title", "TitleGroup",
            "ValidateInput", "ValueDropdown", "VerticalGroup",
            "Header", "Space", "Range", "Min", "TextArea", "Multiline", "Tooltip", "ColorUsage", "GradientUsage", "Delayed", "InspectorName"
        };

        // Phase 2 compatibility (-gmPhase 2): attributes whose drawing arrived in Phase 3. A geometry difference at or below one switches the
        // rest of the pass to the model only.
        private static readonly HashSet<string> PhaseThreeDrawn = new HashSet<string>
        {
            "InfoBox", "Required", "ValidateInput", "MinValue", "MaxValue", "MinMaxSlider", "AssetsOnly", "Title", "TitleGroup", "BoxGroup",
            "VerticalGroup", "ButtonGroup", "EnumToggleButtons", "ValueDropdown", "AssetSelector", "PreviewField", "MultiLineProperty", "SuffixLabel",
            "LabelWidth"
        };

        private static readonly HashSet<string> PhaseThreeGroupKinds = new HashSet<string> { "Vertical", "Box", "Button", "Title" };

        // Phase 3 drawers that replace their member's children: records below them are neither missing nor extra.
        private static readonly HashSet<string> PhaseThreeSubtree = new HashSet<string>
        {
            "MinMaxSlider", "EnumToggleButtons", "ValueDropdown", "AssetSelector", "PreviewField", "MultiLineProperty"
        };

        private static readonly HashSet<string> AllowFields = CreateAllowFields();

        public static string[] ModelFieldsFor(int phase)
        {
            return phase >= 4 ? PhaseFourModelFields : ModelFields;
        }

        /// <summary>
        /// A list role's Odin items without the dropped items (see <see cref="DroppedListMenuItems"/>), then without separators left at an
        /// edge or next to another separator; <paramref name="dropped"/> counts the removed items, separators included.
        /// </summary>
        public static string[] FilterOdinListMenu(string role, string[] items, out int dropped)
        {
            List<string> kept = new List<string>();
            dropped = 0;
            foreach (string item in items ?? Array.Empty<string>())
            {
                string name = item ?? string.Empty;
                if (name.EndsWith(DisabledSuffix, StringComparison.Ordinal))
                {
                    name = name.Substring(0, name.Length - DisabledSuffix.Length);
                }

                bool drop = DroppedListMenuItems.Contains(name) || name.StartsWith(DroppedListMenuPrefix, StringComparison.Ordinal) ||
                    (role == GoldenMasterKinds.MenuListHeader && name == ChangeTypeItem);
                if (drop)
                {
                    dropped++;
                    continue;
                }

                if (item == MenuSeparator && (kept.Count == 0 || kept[kept.Count - 1] == MenuSeparator))
                {
                    dropped++;
                    continue;
                }

                kept.Add(item);
            }

            while (kept.Count > 0 && kept[kept.Count - 1] == MenuSeparator)
            {
                kept.RemoveAt(kept.Count - 1);
                dropped++;
            }

            return kept.ToArray();
        }

        public static bool IsGeometryField(string field)
        {
            return field == "x" || field == "y" || field == "width" || field == "height";
        }

        public static bool IsAllowField(string field)
        {
            return AllowFields.Contains(field);
        }

        public static bool IsCollectionKind(string kind)
        {
            return CollectionKinds.Contains(kind ?? string.Empty);
        }

        public static bool IsFixtureType(string type)
        {
            return type != null && type.StartsWith(FixturePrefix, StringComparison.Ordinal);
        }

        /// <summary>True when either pass of the entry holds a list, managed-reference or inline-editor record.</summary>
        public static bool HasCollection(GoldenMasterEntry entry)
        {
            return HasCollection(entry.properties) || HasCollection(entry.expanded);
        }

        /// <summary>Equal names match; Odin's editor matches the Quetz fallback editor of the host kind (either one when it is unknown).</summary>
        public static bool MapEditor(string odinEditor, string quetzEditor, GoldenMasterHostKind hostKind)
        {
            if (odinEditor == quetzEditor)
            {
                return true;
            }

            if (odinEditor != OdinEditor)
            {
                return false;
            }

            switch (hostKind)
            {
                case GoldenMasterHostKind.MonoBehaviour:
                    return quetzEditor == MonoBehaviourEditor;
                case GoldenMasterHostKind.ScriptableObject:
                    return quetzEditor == ScriptableObjectEditor;
                default:
                    return quetzEditor == MonoBehaviourEditor || quetzEditor == ScriptableObjectEditor;
            }
        }

        /// <summary>The compared attribute names of a record; Odin's method records under a ButtonGroup drop the ShowInInspector Odin implies.</summary>
        public static HashSet<string> AttributeSet(GoldenMasterProperty record, bool isOdin)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            if (record.attributes == null)
            {
                return names;
            }

            foreach (string name in record.attributes)
            {
                if (name != null && ComparedAttributes.Contains(name))
                {
                    names.Add(name);
                }
            }

            if (isOdin && IsButtonGroupMethod(record))
            {
                names.Remove("ShowInInspector");
            }

            return names;
        }

        public static bool IsButtonGroupMethod(GoldenMasterProperty record)
        {
            return record.kind == GoldenMasterKinds.Method && HasAttribute(record, "ButtonGroup");
        }

        /// <summary>The index of each record's parent record in preorder; -1 at the root.</summary>
        public static int[] Parents(List<GoldenMasterProperty> records)
        {
            int[] parents = new int[records.Count];
            List<int> stack = new List<int>();
            for (int i = 0; i < records.Count; i++)
            {
                int depth = Math.Max(0, records[i].depth);
                if (stack.Count > depth)
                {
                    stack.RemoveRange(depth, stack.Count - depth);
                }

                parents[i] = stack.Count > 0 ? stack[stack.Count - 1] : -1;
                stack.Add(i);
            }

            return parents;
        }

        /// <summary>
        /// y relative to an anchor: the bottom of the previous visible sibling under the same parent record, or the parent's y (0 at the
        /// root). One taller block then shows as one difference instead of moving everything below it.
        /// </summary>
        public static double[] RelativeY(List<GoldenMasterProperty> records, int[] parents)
        {
            double[] result = new double[records.Count];
            Dictionary<int, double> lastBottom = new Dictionary<int, double>();
            for (int i = 0; i < records.Count; i++)
            {
                int parent = parents[i];
                if (!lastBottom.TryGetValue(parent, out double anchor))
                {
                    anchor = parent >= 0 ? Coordinate(records[parent].y) : 0d;
                }

                result[i] = Coordinate(records[i].y) - anchor;
                if (records[i].visible)
                {
                    lastBottom[parent] = Coordinate(records[i].y) + Coordinate(records[i].height);
                }
            }

            return result;
        }

        /// <summary>A recorded coordinate as the two-decimal value the dumper wrote, so float parsing adds no error to the tolerance.</summary>
        public static double Coordinate(float value)
        {
            return Math.Round(value, 2, MidpointRounding.ToEven);
        }

        /// <summary>
        /// Records with an ancestor (not themselves) whose Phase 3 drawer replaces its children; empty from phase 3 on, when every drawer is
        /// Quetz's and no subtree is exempt from missing or extra.
        /// </summary>
        public static HashSet<int> PhaseThreeSubtreeOf(List<GoldenMasterProperty> records, int[] parents, int phase)
        {
            HashSet<int> excluded = new HashSet<int>();
            if (phase >= 3)
            {
                return excluded;
            }

            for (int i = 0; i < records.Count; i++)
            {
                for (int parent = parents[i]; parent >= 0; parent = parents[parent])
                {
                    if (HasAnyAttribute(records[parent], PhaseThreeSubtree))
                    {
                        excluded.Add(i);
                        break;
                    }
                }
            }

            return excluded;
        }

        /// <summary>Records that are, or sit below, a list, managed-reference or inline-editor record.</summary>
        public static HashSet<int> CollectionSubtreeOf(List<GoldenMasterProperty> records, int[] parents)
        {
            HashSet<int> inside = new HashSet<int>();
            for (int i = 0; i < records.Count; i++)
            {
                for (int current = i; current >= 0; current = parents[current])
                {
                    if (IsCollectionKind(records[current].kind))
                    {
                        inside.Add(i);
                        break;
                    }
                }
            }

            return inside;
        }

        /// <summary>
        /// True when the record or an ancestor carries a Phase 3 drawn attribute or is a group of a Phase 3 kind; always false from phase 3
        /// on, when no attribute stops the geometry comparison.
        /// </summary>
        public static bool IsPhaseThree(List<GoldenMasterProperty> records, int[] parents, int index, int phase)
        {
            if (phase >= 3)
            {
                return false;
            }

            for (int current = index; current >= 0; current = parents[current])
            {
                GoldenMasterProperty record = records[current];
                if (HasAnyAttribute(record, PhaseThreeDrawn))
                {
                    return true;
                }

                if (record.kind == GoldenMasterKinds.Group && PhaseThreeGroupKinds.Contains(record.groupKind ?? string.Empty))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>The value of a model field as text, with null and empty treated alike.</summary>
        public static string ModelValue(GoldenMasterProperty record, string field)
        {
            switch (field)
            {
                case "unityPath":
                    return record.unityPath ?? string.Empty;
                case "kind":
                    return record.kind ?? string.Empty;
                case "depth":
                    return Format(record.depth);
                case "siblingIndex":
                    return Format(record.siblingIndex);
                case "groupKind":
                    return record.groupKind ?? string.Empty;
                case "groupId":
                    return record.groupId ?? string.Empty;
                case "valueType":
                    return record.valueType ?? string.Empty;
                case "managedType":
                    return record.managedType ?? string.Empty;
                case "label":
                    return record.label ?? string.Empty;
                case "labelHidden":
                    return Format(record.labelHidden);
                case "visible":
                    return Format(record.visible);
                case "valueState":
                    return record.valueState ?? string.Empty;
                case "prefabOverride":
                    return Format(record.prefabOverride);
                case "expanded":
                    return Format(record.expanded);
                case "listCount":
                    return Format(record.listCount);
                case "targetCounts":
                    return record.targetCounts == null || record.targetCounts.Length == 0 ? string.Empty : "[" + string.Join(",", Formatted(record.targetCounts)) + "]";
                case "targetManagedTypes":
                    return record.targetManagedTypes == null || record.targetManagedTypes.Length == 0 ? string.Empty : "[" + string.Join("|", record.targetManagedTypes) + "]";
                default:
                    return string.Empty;
            }
        }

        private static string Format(int value)
        {
            return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string[] Formatted(int[] values)
        {
            string[] texts = new string[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                texts[i] = Format(values[i]);
            }

            return texts;
        }

        private static string Format(bool value)
        {
            return value ? "true" : "false";
        }

        private static bool HasCollection(List<GoldenMasterProperty> records)
        {
            if (records == null)
            {
                return false;
            }

            foreach (GoldenMasterProperty record in records)
            {
                if (IsCollectionKind(record.kind))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAttribute(GoldenMasterProperty record, string name)
        {
            if (record.attributes == null)
            {
                return false;
            }

            foreach (string attribute in record.attributes)
            {
                if (attribute == name)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasAnyAttribute(GoldenMasterProperty record, HashSet<string> names)
        {
            if (record.attributes == null)
            {
                return false;
            }

            foreach (string attribute in record.attributes)
            {
                if (attribute != null && names.Contains(attribute))
                {
                    return true;
                }
            }

            return false;
        }

        private static HashSet<string> CreateAllowFields()
        {
            // A row may name one geometry field (x, y, width, height) as well as all four ("geometry"): a departure that moves a record
            // horizontally only allows x and width (GoldenMaster.md, Tolerant compare).
            HashSet<string> fields = new HashSet<string>(PhaseFourModelFields)
            {
                "attributes", "geometry", "missing", "extra", "entry", "dirtied", "*", "editorType", "error", "targetCount", "kind", "type",
                "contextMenus", "census", "x", "y", "width", "height"
            };
            return fields;
        }
    }

    /// <summary>
    /// The domain half of the compare's rules: which host type an entry's type name is, and where a census type's script lives. Lookups
    /// are built lazily and only from public Unity APIs (TypeCache, the MonoScript assets, git).
    /// </summary>
    internal sealed class GoldenMasterTypeIndex
    {
        private const int GitTimeoutMilliseconds = 10000;

        // git ls-files --error-unmatch exits 1 for a path that is not in the index; a fatal error exits 128.
        private const int GitPathspecUnmatched = 1;

        private Dictionary<string, Type> types;
        private Dictionary<Type, string> scripts;

        /// <summary>The fallback editor kind for an entry: from its type when this domain has it, else from the entry kind.</summary>
        public GoldenMasterHostKind HostKindOf(GoldenMasterEntry entry)
        {
            return HostKindOfType(entry.type, entry.kind);
        }

        public GoldenMasterHostKind HostKindOfType(string typeName, string entryKind)
        {
            Type type = Find(typeName);
            if (type != null)
            {
                if (typeof(MonoBehaviour).IsAssignableFrom(type))
                {
                    return GoldenMasterHostKind.MonoBehaviour;
                }

                if (typeof(ScriptableObject).IsAssignableFrom(type))
                {
                    return GoldenMasterHostKind.ScriptableObject;
                }
            }

            switch (entryKind)
            {
                case GoldenMasterKinds.PrefabComponent:
                case GoldenMasterKinds.SceneComponent:
                    return GoldenMasterHostKind.MonoBehaviour;
                case GoldenMasterKinds.Asset:
                case GoldenMasterKinds.SubAsset:
                    return GoldenMasterHostKind.ScriptableObject;
                default:
                    return GoldenMasterHostKind.Unknown;
            }
        }

        /// <summary>
        /// The census rule (GoldenMaster.md, Tolerant compare): a type is only reported when this domain does not have it, or its script lives under
        /// Assets/Plugins/, Assets/ThirdParty/ or Packages/, or git says it does not track its script; when git cannot tell, the type is
        /// not reported. <paramref name="where"/> says which.
        /// </summary>
        public bool IsUntrackedOrThirdParty(string typeName, out string where)
        {
            Type type = Find(typeName);
            if (type == null)
            {
                where = "not in this domain";
                return true;
            }

            string path = ScriptPath(type);
            if (string.IsNullOrEmpty(path))
            {
                where = "no script asset";
                return false;
            }

            if (path.StartsWith("Assets/Plugins/", StringComparison.Ordinal) || path.StartsWith("Assets/ThirdParty/", StringComparison.Ordinal) ||
                path.StartsWith("Packages/", StringComparison.Ordinal))
            {
                where = "third-party: " + path;
                return true;
            }

            GitResult tracked = GitRunner.Run(GoldenMasterEnvironment.ProjectRoot, $"ls-files --error-unmatch -- \"{path}\"", GitTimeoutMilliseconds);
            if (tracked.Succeeded)
            {
                where = "tracked: " + path;
                return false;
            }

            if (tracked.ExitCode == GitPathspecUnmatched)
            {
                where = "untracked: " + path;
                return true;
            }

            // A fatal git error (128: no repository, an unsafe directory), a usage error or a git that did not run says nothing about
            // the script, so the census finding fails rather than being reported.
            where = $"git could not classify {path}: {FirstLine(tracked.StandardError)}";
            return false;
        }

        private static string FirstLine(string text)
        {
            string trimmed = (text ?? string.Empty).Trim();
            int newline = trimmed.IndexOf('\n');
            string line = newline >= 0 ? trimmed.Substring(0, newline).TrimEnd() : trimmed;
            return line.Length > 0 ? line : "no message";
        }

        public Type Find(string typeName)
        {
            if (string.IsNullOrEmpty(typeName))
            {
                return null;
            }

            if (types == null)
            {
                types = new Dictionary<string, Type>(StringComparer.Ordinal);
                AddTypes(TypeCache.GetTypesDerivedFrom<MonoBehaviour>());
                AddTypes(TypeCache.GetTypesDerivedFrom<ScriptableObject>());
            }

            types.TryGetValue(typeName, out Type type);
            return type;
        }

        private void AddTypes(TypeCache.TypeCollection collection)
        {
            foreach (Type type in collection)
            {
                string name = TypeNames.Format(type);
                if (!types.ContainsKey(name))
                {
                    types.Add(name, type);
                }
            }
        }

        private string ScriptPath(Type type)
        {
            if (scripts == null)
            {
                scripts = new Dictionary<Type, string>();
                foreach (string guid in AssetDatabase.FindAssets("t:MonoScript"))
                {
                    string path = AssetDatabase.GUIDToAssetPath(guid);
                    AddScript(AssetDatabase.LoadAssetAtPath<MonoScript>(path), path);
                }

                foreach (MonoScript script in MonoImporter.GetAllRuntimeMonoScripts())
                {
                    AddScript(script, AssetDatabase.GetAssetPath(script));
                }
            }

            scripts.TryGetValue(type, out string result);
            return result;
        }

        private void AddScript(MonoScript script, string path)
        {
            Type type = script != null ? script.GetClass() : null;
            if (type != null && !string.IsNullOrEmpty(path) && !scripts.ContainsKey(type))
            {
                scripts.Add(type, path);
            }
        }
    }
}