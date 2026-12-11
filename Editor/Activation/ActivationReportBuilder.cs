using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Drawing;
using PD.QuetzInspector.Editor.Editors;
using PD.QuetzInspector.Editor.Utilities;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>
    /// Builds the activation report in one pass: every MonoBehaviour and ScriptableObject type of project code, and of packages whose
    /// assemblies use Quetz; whether Quetz activates it, the editor Unity picks for it, and the members whose Quetz attributes change
    /// nothing or whose drawing departs from Odin. Members are walked as Unity serializes them, into nested serialized types of project
    /// code down to Unity's depth limit, so an attribute inside a nested type is reported under its host.
    /// </summary>
    internal static class ActivationReportBuilder
    {
        private const string ProgressTitle = "Quetz Activation Report";
        private const string NotActivated = "no Quetz attribute, project drawer target or [SerializeReference] field";
        private const int MaxDepth = 10;
        private const int ProgressStride = 8;

        private const BindingFlags DeclaredMembers = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
            BindingFlags.NonPublic;

#if ODIN_INSPECTOR
        public static readonly bool OdinInstalled = true;
#else
        public static readonly bool OdinInstalled = false;
#endif

#if QUETZ_DISABLE_FALLBACK_EDITOR
        public static readonly bool FallbackDisabled = true;
#else
        public static readonly bool FallbackDisabled = false;
#endif

        /// <summary>Scans under a cancelable progress bar; null when the person cancels.</summary>
        public static ActivationReport Build()
        {
            Stopwatch watch = Stopwatch.StartNew();
            ActivationReport report = new ActivationReport
            {
                ScannedAt = DateTime.Now,
                OdinInstalled = OdinInstalled,
                FallbackDisabled = FallbackDisabled
            };

            try
            {
                EditorUtility.DisplayProgressBar(ProgressTitle, "Collecting types, editors and scripts", 0f);
                Scan scan = new Scan();
                ActivationReportDepartures.Reset();
                List<Type> candidates = Candidates(scan);
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (i % ProgressStride == 0 &&
                        EditorUtility.DisplayCancelableProgressBar(ProgressTitle, TypeNames.Format(candidates[i]), (float)i / candidates.Count))
                    {
                        return null;
                    }

                    ActivationReportType entry = Analyze(candidates[i], scan);
                    if (entry != null)
                    {
                        report.Types.Add(entry);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            report.Types.Sort((left, right) => string.CompareOrdinal(left.Name, right.Name));
            Count(report);
            report.Seconds = watch.Elapsed.TotalSeconds;
            return report;
        }

        private static List<Type> Candidates(Scan scan)
        {
            List<Type> candidates = new List<Type>();
            foreach (Type type in TypeCache.GetTypesDerivedFrom<MonoBehaviour>())
            {
                if (IsCandidate(type, scan))
                {
                    candidates.Add(type);
                }
            }

            foreach (Type type in TypeCache.GetTypesDerivedFrom<ScriptableObject>())
            {
                if (IsCandidate(type, scan))
                {
                    candidates.Add(type);
                }
            }

            return candidates;
        }

        /// <summary>Types an inspector shows: neither editors, windows nor editor singletons, nor the package's own.</summary>
        private static bool IsCandidate(Type type, Scan scan)
        {
            if (!InspectorFeatureScanner.IsInspectableHostType(type) || QuetzFeatures.IsExcluded(type) || type.IsSubclassOf(typeof(UnityEditor.Editor)) ||
                type.IsSubclassOf(typeof(EditorWindow)) || IsEditorSingleton(type))
            {
                return false;
            }

            Assembly assembly = type.Assembly;
            return !assembly.IsDynamic && (scan.Scanner.IsProjectCode(assembly) || scan.UsesQuetz(assembly));
        }

        private static bool IsEditorSingleton(Type type)
        {
            if (type.IsDefined(typeof(FilePathAttribute), true))
            {
                return true;
            }

            for (Type current = type.BaseType; current != null; current = current.BaseType)
            {
                if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ScriptableSingleton<>))
                {
                    return true;
                }
            }

            return false;
        }

        private static ActivationReportType Analyze(Type type, Scan scan)
        {
            ActivationReportType entry = new ActivationReportType
            {
                Type = type,
                Name = TypeNames.Format(type),
                Kind = typeof(MonoBehaviour).IsAssignableFrom(type) ? "MonoBehaviour" : "ScriptableObject",
                IsProjectCode = scan.Scanner.IsProjectCode(type.Assembly)
            };

            entry.Script = scan.FindScript(type);
            entry.ScriptPath = entry.Script != null ? AssetDatabase.GetAssetPath(entry.Script) : null;
            try
            {
                bool optedOut = type.IsDefined(typeof(DisableQuetzInspectorAttribute), true);
                entry.Activated = QuetzActivation.IsActivated(type, out string reason);
                entry.Reason = entry.Activated ? reason : optedOut ? "opted out with [DisableQuetzInspector]" : NotActivated;
                ClassifyEditor(entry, scan);
                DecideDrawn(entry, optedOut);
                new Walker(entry, scan).WalkHost();
            }
            catch (Exception exception)
            {
                // Reading a type runs project code (attribute constructors, type loads): a type that cannot be read is reported, not fatal.
                entry.Error = exception.GetType().Name + ": " + exception.Message;
            }

            if (!entry.IsProjectCode && !entry.Activated && entry.Members.Count == 0 && entry.Error == null)
            {
                return null;
            }

            Finish(entry);
            return entry;
        }

        private static void ClassifyEditor(ActivationReportType entry, Scan scan)
        {
            string name = EditorTypeResolver.ResolveForType(entry.Type);
            if (name == EditorTypeResolver.Unknown)
            {
                entry.EditorKind = ActivationEditorKind.Unknown;
                entry.Editor = "unknown: Unity's editor lookup failed";
                return;
            }

            if (name == EditorTypeResolver.Default)
            {
                // With Odin installed the fallback editors are compiled out, and they take over once Odin and its define are removed.
                bool fallbackLater = OdinInstalled && !FallbackDisabled;
                entry.EditorKind = fallbackLater ? ActivationEditorKind.QuetzFallback : ActivationEditorKind.UnityDefault;
                entry.Editor = fallbackLater ? "Unity's default now, Quetz's fallback without Odin" : "Unity's default";
                return;
            }

            Type editor = scan.FindEditor(name);
            if (editor == typeof(QuetzMonoBehaviourFallbackEditor) || editor == typeof(QuetzScriptableObjectFallbackEditor))
            {
                entry.EditorKind = ActivationEditorKind.QuetzFallback;
                entry.Editor = "Quetz's fallback";
                return;
            }

            if (editor != null && typeof(QuetzEditor).IsAssignableFrom(editor))
            {
                entry.EditorKind = ActivationEditorKind.ProjectQuetzEditor;
                entry.Editor = name + " (a QuetzEditor)";
                return;
            }

            if (OdinInstalled && IsOdinEditor(name, editor))
            {
                if (editor != null && scan.Scanner.IsProjectCode(editor.Assembly))
                {
                    entry.EditorKind = ActivationEditorKind.ProjectQuetzEditor;
                    entry.Editor = name + " (on Odin's editor; a QuetzEditor after code transfer)";
                    return;
                }

                entry.EditorKind = FallbackDisabled ? ActivationEditorKind.UnityDefault : ActivationEditorKind.QuetzFallback;
                entry.Editor = name + (FallbackDisabled ? " (Odin's; Unity's default without Odin)" : " (Odin's; Quetz's fallback without Odin)");
                return;
            }

            entry.EditorKind = ActivationEditorKind.CustomEditor;
            entry.Editor = name;
        }

        private static bool IsOdinEditor(string name, Type editor)
        {
            if (name.StartsWith("Sirenix.", StringComparison.Ordinal))
            {
                return true;
            }

            for (Type current = editor; current != null; current = current.BaseType)
            {
                if (current.Assembly.GetName().Name.StartsWith("Sirenix.", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static void DecideDrawn(ActivationReportType entry, bool optedOut)
        {
            switch (entry.EditorKind)
            {
                case ActivationEditorKind.ProjectQuetzEditor:
                    // A QuetzEditor draws the Quetz tree whatever the activation says, when its OnInspectorGUI calls the base.
                    entry.Drawn = true;
                    break;
                case ActivationEditorKind.UnityDefault:
                    entry.NotDrawnReason = FallbackDisabled ? "QUETZ_DISABLE_FALLBACK_EDITOR is defined" : "Unity's default inspector";
                    break;
                case ActivationEditorKind.CustomEditor:
                    entry.NotDrawnReason = "its editor " + entry.Editor + " wins";
                    break;
                default:
                    // Quetz's fallback, also assumed when the lookup failed: it draws activated types only.
                    entry.Drawn = entry.Activated;
                    entry.NotDrawnReason = entry.Activated ? null : optedOut ? "[DisableQuetzInspector]" : "not activated: Unity's default inspector";
                    break;
            }
        }

        private static void Finish(ActivationReportType entry)
        {
            foreach (ActivationReportMember member in entry.Members)
            {
                if (member.IsInert)
                {
                    entry.InertCount++;
                }

                if (member.HasDepartures)
                {
                    entry.DepartureCount++;
                }

                member.SearchText = Lower(member.Path, member.Attributes, member.InertReason, member.DepartureText);
            }

            entry.SearchText = Lower(entry.Name, entry.Kind, entry.Reason, entry.Editor, entry.NotDrawnReason, entry.ScriptPath, entry.Error);
        }

        private static string Lower(params string[] parts)
        {
            return string.Join("\n", parts).ToLowerInvariant();
        }

        private static void Count(ActivationReport report)
        {
            foreach (ActivationReportType entry in report.Types)
            {
                report.Activated += entry.Activated ? 1 : 0;
                report.Drawn += entry.Drawn ? 1 : 0;
                report.TypesWithInert += entry.InertCount > 0 ? 1 : 0;
                report.TypesWithDepartures += entry.DepartureCount > 0 ? 1 : 0;
                report.InertMembers += entry.InertCount;
                report.DepartureMembers += entry.DepartureCount;
                report.Unreadable += entry.Error != null ? 1 : 0;
            }
        }

        private static bool IsBelowUnityBase(Type type)
        {
            return type != null && type != typeof(object) && type != typeof(ValueType) && type != typeof(MonoBehaviour) && type != typeof(ScriptableObject) &&
                type != typeof(Behaviour) && type != typeof(Component) && type != typeof(Object);
        }

        /// <summary>What one scan looks up many times: project assemblies, editor types by name, script assets by class.</summary>
        private sealed class Scan
        {
            public readonly InspectorFeatureScanner Scanner = QuetzFeatures.CreateScanner();
            public readonly Assembly Runtime = typeof(ShowIfAttribute).Assembly;
            public readonly HashSet<Type> DrawerAttributes = new HashSet<Type>(DrawerCatalog.TargetAttributeTypes);
            public readonly HashSet<Type> Walking = new HashSet<Type>();

            private readonly Dictionary<string, Type> editors = new Dictionary<string, Type>(StringComparer.Ordinal);
            private readonly Dictionary<Type, MonoScript> scripts = new Dictionary<Type, MonoScript>();
            private readonly Dictionary<Assembly, bool> usesQuetz = new Dictionary<Assembly, bool>();

            public Scan()
            {
                // The resolver names the editor; the name leads back to the type. Two editors with one name stay unresolved.
                foreach (Type editor in TypeCache.GetTypesDerivedFrom<UnityEditor.Editor>())
                {
                    string name = TypeNames.Format(editor);
                    editors[name] = editors.ContainsKey(name) ? null : editor;
                }

                foreach (MonoScript script in MonoImporter.GetAllRuntimeMonoScripts())
                {
                    Type type = script != null ? script.GetClass() : null;
                    if (type != null && !scripts.ContainsKey(type))
                    {
                        scripts.Add(type, script);
                    }
                }
            }

            public Type FindEditor(string name)
            {
                editors.TryGetValue(name, out Type editor);
                return editor;
            }

            /// <summary>Runtime scripts are indexed up front; a type of an editor assembly is looked up by its file name.</summary>
            public MonoScript FindScript(Type type)
            {
                if (scripts.TryGetValue(type, out MonoScript found))
                {
                    return found;
                }

                if (!type.IsNested)
                {
                    foreach (string guid in AssetDatabase.FindAssets(type.Name + " t:MonoScript"))
                    {
                        MonoScript script = AssetDatabase.LoadAssetAtPath<MonoScript>(AssetDatabase.GUIDToAssetPath(guid));
                        if (script != null && script.GetClass() == type)
                        {
                            found = script;
                            break;
                        }
                    }
                }

                scripts[type] = found;
                return found;
            }

            /// <summary>Only an assembly that references the package's runtime can carry its attributes.</summary>
            public bool UsesQuetz(Assembly assembly)
            {
                if (!usesQuetz.TryGetValue(assembly, out bool uses))
                {
                    string runtimeName = Runtime.GetName().Name;
                    foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
                    {
                        if (reference.Name == runtimeName)
                        {
                            uses = true;
                            break;
                        }
                    }

                    usesQuetz.Add(assembly, uses);
                }

                return uses;
            }

            public bool IsQuetzAttribute(Type type)
            {
                return (type.Assembly == Runtime && type != typeof(DisableQuetzInspectorAttribute) && type != typeof(DontApplyToListElementsAttribute)) ||
                    DrawerAttributes.Contains(type);
            }
        }

        /// <summary>
        /// Walks one host type: its class-level attributes, then each level's fields, properties and methods as the tree finds them (Unity
        /// serialized fields and [ShowInInspector] members, buttons on parameterless methods), into nested serialized types.
        /// </summary>
        private sealed class Walker
        {
            private readonly ActivationReportType entry;
            private readonly Scan scan;
            private readonly string hostInert;
            private readonly bool onComponent;

            public Walker(ActivationReportType entry, Scan scan)
            {
                this.entry = entry;
                this.scan = scan;
                hostInert = entry.Drawn ? null : "Quetz does not draw the type: " + entry.NotDrawnReason;
                onComponent = typeof(MonoBehaviour).IsAssignableFrom(entry.Type);
            }

            public void WalkHost()
            {
                foreach (Type level in Chain(entry.Type))
                {
                    List<string> names = QuetzNames(Attributes(level, false));
                    if (names.Count > 0)
                    {
                        AddRow("(class) " + TypeNames.Format(level), names, new List<string>(), hostInert, null);
                    }
                }

                scan.Walking.Clear();
                scan.Walking.Add(entry.Type);
                WalkType(entry.Type, string.Empty, hostInert, 0);
            }

            private void WalkType(Type type, string prefix, string inherited, int depth)
            {
                foreach (Type level in Chain(type))
                {
                    foreach (FieldInfo field in level.GetFields(DeclaredMembers))
                    {
                        Field(field, prefix, inherited, depth);
                    }

                    foreach (PropertyInfo property in level.GetProperties(DeclaredMembers))
                    {
                        Property(property, prefix, inherited);
                    }

                    foreach (MethodInfo method in level.GetMethods(DeclaredMembers))
                    {
                        Method(method, prefix, inherited);
                    }
                }
            }

            private void Field(FieldInfo field, string prefix, string inherited, int depth)
            {
                Attribute[] own = Attributes(field, false);
                Attribute[] ofType = Attributes(field.FieldType, true);
                bool managed = field.IsDefined(typeof(SerializeReference), false);
                bool shown = field.IsDefined(typeof(ShowInInspectorAttribute), false);
                string notSerialized = NotSerializedReason(field, managed);
                bool hidden = notSerialized == null && field.IsDefined(typeof(HideInInspector), false);
                string inert = inherited;
                if (inert == null && !shown)
                {
                    if (notSerialized != null)
                    {
                        inert = "Unity does not serialize it (" + notSerialized + ") and it has no [ShowInInspector]";
                    }
                    else if (hidden)
                    {
                        inert = "[HideInInspector] without [ShowInInspector]";
                    }
                }

                Type element = InspectorFeatureScanner.GetCollectionElementType(field.FieldType);
                string path = prefix + FieldName(field);
                ActivationMemberFacts facts = new ActivationMemberFacts
                {
                    Own = own,
                    OfValueType = ofType,
                    ValueType = field.FieldType,
                    DeclaringType = field.DeclaringType,
                    IsCollection = element != null,
                    IsManagedReference = managed,
                    OnComponent = onComponent
                };

                AddRow(path, QuetzNames(own), QuetzNames(ofType), inert, facts);
                if (notSerialized != null || managed || depth >= MaxDepth)
                {
                    return;
                }

                Type nested = element ?? field.FieldType;
                if (!IsWalkedNestedType(nested) || !scan.Walking.Add(nested))
                {
                    return;
                }

                string childInert = inherited ?? (inert != null ? "inside " + path + ", which Quetz does not draw" : null);
                try
                {
                    WalkType(nested, path + (element != null ? "[]." : "."), childInert, depth + 1);
                }
                finally
                {
                    scan.Walking.Remove(nested);
                }
            }

            private void Property(PropertyInfo property, string prefix, string inherited)
            {
                Attribute[] own = Attributes(property, false);
                List<string> ownNames = QuetzNames(own);
                if (ownNames.Count == 0)
                {
                    return;
                }

                string inert = inherited;
                if (inert == null)
                {
                    if (!property.IsDefined(typeof(ShowInInspectorAttribute), false))
                    {
                        inert = "a property without [ShowInInspector]";
                    }
                    else if (property.GetIndexParameters().Length > 0)
                    {
                        inert = "an indexer";
                    }
                    else if (property.GetGetMethod(true) == null)
                    {
                        inert = "a property without a getter";
                    }
                }

                Attribute[] ofType = Attributes(property.PropertyType, true);
                ActivationMemberFacts facts = new ActivationMemberFacts
                {
                    Own = own,
                    OfValueType = ofType,
                    ValueType = property.PropertyType,
                    DeclaringType = property.DeclaringType,
                    IsCollection = InspectorFeatureScanner.GetCollectionElementType(property.PropertyType) != null,
                    OnComponent = onComponent
                };

                AddRow(prefix + property.Name, ownNames, QuetzNames(ofType), inert, facts);
            }

            private void Method(MethodInfo method, string prefix, string inherited)
            {
                if (method.IsSpecialName)
                {
                    return;
                }

                Attribute[] own = Attributes(method, false);
                List<string> ownNames = QuetzNames(own);
                if (ownNames.Count == 0)
                {
                    return;
                }

                string inert = inherited;
                if (inert == null)
                {
                    if (!IsButton(method))
                    {
                        inert = "a method without [Button]";
                    }
                    else if (method.GetParameters().Length > 0 || method.ContainsGenericParameters)
                    {
                        inert = "a method with parameters or type parameters gets no button";
                    }
                    else if (OverridesButton(method))
                    {
                        inert = "an override: the button keeps the attributes of the method it overrides";
                    }
                }

                ActivationMemberFacts facts = new ActivationMemberFacts { Own = own, DeclaringType = method.DeclaringType, OnComponent = onComponent };
                AddRow(prefix + method.Name + "()", ownNames, new List<string>(), inert, facts);
            }

            /// <summary>
            /// A row is kept for a member with Quetz attributes of its own, or one Quetz draws whose value type carries them or that falls
            /// under a departure. Departures apply only to what Quetz draws.
            /// </summary>
            private void AddRow(string path, List<string> ownNames, List<string> typeNames, string inert, ActivationMemberFacts facts)
            {
                List<ActivationDepartureHit> hits = new List<ActivationDepartureHit>();
                if (inert == null && facts != null)
                {
                    ActivationReportDepartures.Collect(facts, hits);
                }

                if (ownNames.Count == 0 && (inert != null || (typeNames.Count == 0 && hits.Count == 0)))
                {
                    return;
                }

                List<string> names = new List<string>(ownNames);
                foreach (string name in typeNames)
                {
                    if (!names.Contains(name))
                    {
                        names.Add(name);
                    }
                }

                ActivationReportMember member = new ActivationReportMember
                {
                    Path = path,
                    Attributes = string.Join(", ", names),
                    InertReason = inert
                };

                member.Hits.AddRange(hits);
                if (hits.Count > 0)
                {
                    ActivationReportDepartures.Summarize(hits, out member.DepartureIds, out member.DepartureText);
                }

                entry.Members.Add(member);
            }

            private List<string> QuetzNames(Attribute[] attributes)
            {
                List<string> names = new List<string>();
                foreach (Attribute attribute in attributes)
                {
                    Type type = attribute.GetType();
                    if (scan.IsQuetzAttribute(type))
                    {
                        string name = InspectorFeatureScanner.ShortAttributeName(type);
                        if (!names.Contains(name))
                        {
                            names.Add(name);
                        }
                    }
                }

                return names;
            }

            /// <summary>A [Serializable] class or struct whose members can carry Quetz attributes: project code, or a package that uses Quetz.</summary>
            private bool IsWalkedNestedType(Type type)
            {
                return !type.IsPrimitive && !type.IsEnum && type != typeof(string) && !type.IsInterface && !type.IsAbstract && !type.IsPointer &&
                    !typeof(Object).IsAssignableFrom(type) && InspectorFeatureScanner.GetCollectionElementType(type) == null &&
                    (type.Attributes & TypeAttributes.Serializable) != 0 && (scan.Scanner.IsProjectCode(type.Assembly) || scan.UsesQuetz(type.Assembly));
            }

            private static bool IsButton(MethodInfo method)
            {
                return method.IsDefined(typeof(ShowInInspectorAttribute), false) || method.IsDefined(typeof(ButtonGroupAttribute), false);
            }

            /// <summary>The tree lists a button once, at the base declaration and with its attributes (Decisions.md, K2).</summary>
            private static bool OverridesButton(MethodInfo method)
            {
                MethodInfo baseMethod = method.GetBaseDefinition();
                return baseMethod != method && IsBelowUnityBase(baseMethod.DeclaringType) && IsButton(baseMethod);
            }

            private static List<Type> Chain(Type type)
            {
                List<Type> chain = new List<Type>();
                for (Type level = type; IsBelowUnityBase(level); level = level.BaseType)
                {
                    chain.Add(level);
                }

                chain.Reverse();
                return chain;
            }

            private static Attribute[] Attributes(MemberInfo member, bool inherit)
            {
                object[] found;
                try
                {
                    found = member.GetCustomAttributes(inherit);
                }
                catch (Exception exception) when (exception is TypeLoadException || exception is CustomAttributeFormatException ||
                    exception is InvalidOperationException || exception is TargetInvocationException)
                {
                    // Attributes whose types fail to load, or whose constructors throw, are drawn by nobody.
                    return Array.Empty<Attribute>();
                }

                List<Attribute> attributes = new List<Attribute>(found.Length);
                foreach (object item in found)
                {
                    if (item is Attribute attribute)
                    {
                        attributes.Add(attribute);
                    }
                }

                return attributes.ToArray();
            }

            /// <summary>"Name" for the backing field of an auto-property with [field: ...] attributes.</summary>
            private static string FieldName(FieldInfo field)
            {
                string name = field.Name;
                int end = name.IndexOf(">k__BackingField", StringComparison.Ordinal);
                return name.StartsWith("<", StringComparison.Ordinal) && end > 1 ? name.Substring(1, end - 1) : name;
            }

            /// <summary>Why Unity does not serialize the field, or null when it does; a [SerializeReference] field always counts as serialized.</summary>
            private static string NotSerializedReason(FieldInfo field, bool managed)
            {
                if (field.IsLiteral)
                {
                    return "a constant";
                }

                if (field.IsStatic)
                {
                    return "static";
                }

                if (field.IsInitOnly)
                {
                    return "readonly";
                }

                if (field.IsDefined(typeof(NonSerializedAttribute), false))
                {
                    return "[NonSerialized]";
                }

                if (managed)
                {
                    return null;
                }

                if (!field.IsPublic && !field.IsDefined(typeof(SerializeField), false))
                {
                    return "not public and no [SerializeField]";
                }

                return NotSerializedType(field.FieldType);
            }

            /// <summary>Errs towards "serialized": only types Unity is known to skip are named.</summary>
            private static string NotSerializedType(Type fieldType)
            {
                Type type = fieldType;
                Type element = InspectorFeatureScanner.GetCollectionElementType(type);
                if (element != null)
                {
                    if (InspectorFeatureScanner.GetCollectionElementType(element) != null)
                    {
                        return "a list of lists";
                    }

                    type = element;
                }

                if (type.IsPrimitive || type.IsEnum || type == typeof(string) || typeof(Object).IsAssignableFrom(type))
                {
                    return null;
                }

                if (type.IsPointer || typeof(Delegate).IsAssignableFrom(type))
                {
                    return TypeNames.Format(type) + " is not serializable";
                }

                if (type.IsInterface || type.IsAbstract)
                {
                    return TypeNames.Format(type) + " is abstract and the field has no [SerializeReference]";
                }

                string space = type.Namespace ?? string.Empty;
                if (space == "System" || space.StartsWith("System.", StringComparison.Ordinal))
                {
                    return TypeNames.Format(type) + " is not serializable by Unity";
                }

                if (space.StartsWith("UnityEngine", StringComparison.Ordinal) || space.StartsWith("Unity.", StringComparison.Ordinal))
                {
                    return null;
                }

                return (type.Attributes & TypeAttributes.Serializable) != 0 ? null : TypeNames.Format(type) + " has no [Serializable]";
            }
        }
    }
}