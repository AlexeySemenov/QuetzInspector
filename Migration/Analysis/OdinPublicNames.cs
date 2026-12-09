using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using PD.QuetzInspector.Migration.Mapping;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>A public Odin type known from the XML documentation: its namespace, simple name, generic arity and member names.</summary>
    internal sealed class OdinType
    {
        private readonly HashSet<string> members = new HashSet<string>(StringComparer.Ordinal);

        public OdinType(string fullName, string ns, string name, int arity)
        {
            FullName = fullName;
            Namespace = ns;
            Name = name;
            Arity = arity;
        }

        /// <summary>As the documentation writes it, with the arity: "Sirenix.OdinInspector.Editor.OdinValueDrawer`1".</summary>
        public string FullName { get; }

        public string Namespace { get; }

        /// <summary>Without the arity.</summary>
        public string Name { get; }

        public int Arity { get; }

        /// <summary>Names of the documented fields, properties, methods and events, without parameters or generic arity.</summary>
        public IReadOnlyCollection<string> Members => members;

        public bool HasMember(string name)
        {
            return members.Contains(name);
        }

        internal void AddMember(string name)
        {
            members.Add(name);
        }
    }

    /// <summary>
    /// Type and member names from Odin's public XML documentation, which ships next to its DLLs. Only the 'name' attributes of
    /// member entries are read; the DLLs are never loaded. Types come from T: entries and from member prefixes, because some
    /// types have members documented but no entry of their own.
    /// </summary>
    internal sealed class OdinPublicNames
    {
        public const string FallbackFolder = "Assets/Plugins/Sirenix/Assemblies";
        public const string AssemblyPrefix = "Sirenix.";

        private readonly Dictionary<string, OdinType> byFullName = new Dictionary<string, OdinType>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<OdinType>> byName = new Dictionary<string, List<OdinType>>(StringComparer.Ordinal);
        private readonly HashSet<string> attributeNamespaces = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> sourceFiles = new List<string>();

        public static OdinPublicNames Empty { get; } = new OdinPublicNames();

        public bool IsLoaded => byFullName.Count > 0;

        public IReadOnlyList<string> SourceFiles => sourceFiles;

        public int TypeCount => byFullName.Count;

        public IReadOnlyCollection<OdinType> Types => byFullName.Values;

        /// <summary>The XML files next to the Sirenix DLLs among the precompiled assemblies, then Odin's default folder; absolute paths.</summary>
        public static List<string> Locate(string projectRoot, IEnumerable<string> precompiledAssemblyPaths)
        {
            List<string> found = new List<string>();
            HashSet<string> seen = new HashSet<string>(MigrationPaths.PathComparer);
            if (precompiledAssemblyPaths != null)
            {
                foreach (string assemblyPath in precompiledAssemblyPaths)
                {
                    string name = Path.GetFileName(assemblyPath ?? string.Empty);
                    if (!name.StartsWith(AssemblyPrefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string absolute = Path.IsPathRooted(assemblyPath) ? assemblyPath : Path.Combine(projectRoot, assemblyPath);
                    AddIfExists(Path.ChangeExtension(absolute, ".xml"), found, seen);
                }
            }

            string folder = MigrationPaths.ToAbsolute(projectRoot, FallbackFolder);
            if (Directory.Exists(folder))
            {
                string[] files;
                try
                {
                    files = Directory.GetFiles(folder, AssemblyPrefix + "*.xml");
                }
                catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
                {
                    files = Array.Empty<string>();
                }

                Array.Sort(files, StringComparer.Ordinal);
                foreach (string file in files)
                {
                    AddIfExists(file, found, seen);
                }
            }

            return found;
        }

        /// <summary>Reads the names from the XML files. A file that cannot be read, or no file at all, becomes a warning.</summary>
        public static OdinPublicNames Load(IEnumerable<string> xmlPaths, List<MigrationFinding> findings)
        {
            OdinPublicNames names = new OdinPublicNames();
            List<KeyValuePair<string, string>> members = new List<KeyValuePair<string, string>>();
            foreach (string path in xmlPaths)
            {
                if (ReadFile(path, names, members, findings))
                {
                    names.sourceFiles.Add(MigrationPaths.Normalize(path));
                }
            }

            foreach (KeyValuePair<string, string> member in members)
            {
                names.GetOrAddType(member.Key).AddMember(member.Value);
            }

            names.Index();
            if (!names.IsLoaded)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.OdinDocsMissing, MigrationCategories.Sirenix,
                    "Odin's XML documentation was not found next to the Sirenix DLLs, so Odin names without a Quetz counterpart (attributes, editor types and " +
                    "members) cannot be told apart from project names. Analyze checks only the names Quetz has.", FallbackFolder));
            }
            else if (!names.HasAttributesIn(RewriteMap.AttributesNamespace))
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.OdinDocsMissing, MigrationCategories.Sirenix,
                    $"Odin's XML documentation was read, but none of it documents the attributes of {RewriteMap.AttributesNamespace} " +
                    "(Sirenix.OdinInspector.Attributes.xml is missing or unreadable). Odin attributes without a Quetz counterpart cannot be told apart from " +
                    "project names, so Analyze checks only the attributes Quetz has.", FallbackFolder));
            }

            return names;
        }

        /// <summary>Whether the documentation holds any attribute class of the namespace; when it holds none, lookups there say nothing.</summary>
        public bool HasAttributesIn(string ns)
        {
            return ns != null && attributeNamespaces.Contains(ns);
        }

        public IReadOnlyList<OdinType> FindTypes(string name)
        {
            return name != null && byName.TryGetValue(name, out List<OdinType> found) ? found : (IReadOnlyList<OdinType>)Array.Empty<OdinType>();
        }

        /// <summary>A type of that simple name in the namespace, of any arity; null when there is none.</summary>
        public OdinType FindType(string ns, string name)
        {
            foreach (OdinType type in FindTypes(name))
            {
                if (type.Namespace == ns)
                {
                    return type;
                }
            }

            return null;
        }

        public OdinType FindByFullName(string fullName)
        {
            return fullName != null && byFullName.TryGetValue(fullName, out OdinType type) ? type : null;
        }

        /// <summary>An attribute class of the namespace, named as written or with the Attribute suffix.</summary>
        public OdinType FindAttribute(string ns, string shortName)
        {
            return FindType(ns, shortName + "Attribute") ?? (shortName.EndsWith("Attribute", StringComparison.Ordinal) ? FindType(ns, shortName) : null);
        }

        public bool HasMember(string fullName, string member)
        {
            OdinType type = FindByFullName(fullName);
            return type != null && type.HasMember(member);
        }

        private static void AddIfExists(string path, List<string> found, HashSet<string> seen)
        {
            if (File.Exists(path) && seen.Add(Path.GetFullPath(path)))
            {
                found.Add(path);
            }
        }

        private static bool ReadFile(string path, OdinPublicNames names, List<KeyValuePair<string, string>> members, List<MigrationFinding> findings)
        {
            XmlReaderSettings settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true
            };

            try
            {
                using (XmlReader reader = XmlReader.Create(path, settings))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType == XmlNodeType.Element && reader.Name == "member")
                        {
                            AddEntry(reader.GetAttribute("name"), names, members);
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is XmlException)
            {
                findings.Add(MigrationFinding.Warning(MigrationFindingCodes.OdinDocsMissing, MigrationCategories.Sirenix,
                    $"Odin's XML documentation {Path.GetFileName(path)} cannot be read: {exception.Message}"));
                return false;
            }

            return true;
        }

        private static void AddEntry(string id, OdinPublicNames names, List<KeyValuePair<string, string>> members)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 3 || id[1] != ':')
            {
                return;
            }

            string body = id.Substring(2);
            int parameters = body.IndexOf('(');
            if (parameters >= 0)
            {
                body = body.Substring(0, parameters);
            }

            if (!body.StartsWith(AssemblyPrefix, StringComparison.Ordinal))
            {
                return;
            }

            if (id[0] == 'T')
            {
                names.GetOrAddType(body);
                return;
            }

            int dot = body.LastIndexOf('.');
            if (dot <= 0)
            {
                return;
            }

            string member = body.Substring(dot + 1);
            int arity = member.IndexOf("``", StringComparison.Ordinal);
            if (arity >= 0)
            {
                member = member.Substring(0, arity);
            }

            // Constructors and explicit interface implementations carry '#'; neither is a name code can write.
            if (member.Length > 0 && member.IndexOf('#') < 0)
            {
                members.Add(new KeyValuePair<string, string>(body.Substring(0, dot), member));
            }
            else
            {
                names.GetOrAddType(body.Substring(0, dot));
            }
        }

        private OdinType GetOrAddType(string fullName)
        {
            if (!byFullName.TryGetValue(fullName, out OdinType type))
            {
                type = new OdinType(fullName, string.Empty, string.Empty, 0);
                byFullName.Add(fullName, type);
            }

            return type;
        }

        // Splits every full name into namespace and simple name once all types are known: a prefix that is itself a type makes
        // the rest a nested type, so the namespace ends before the outermost type.
        private void Index()
        {
            List<OdinType> pending = new List<OdinType>(byFullName.Values);
            foreach (OdinType raw in pending)
            {
                string[] segments = raw.FullName.Split('.');
                int namespaceLength = segments.Length - 1;
                for (int length = 1; length < segments.Length; length++)
                {
                    if (byFullName.ContainsKey(string.Join(".", segments, 0, length)))
                    {
                        namespaceLength = length - 1;
                        break;
                    }
                }

                string last = segments[segments.Length - 1];
                int tick = last.IndexOf('`');
                int arity = 0;
                if (tick >= 0)
                {
                    int.TryParse(last.Substring(tick + 1), NumberStyles.None, CultureInfo.InvariantCulture, out arity);
                    last = last.Substring(0, tick);
                }

                OdinType type = new OdinType(raw.FullName, string.Join(".", segments, 0, namespaceLength), last, arity);
                foreach (string member in raw.Members)
                {
                    type.AddMember(member);
                }

                byFullName[raw.FullName] = type;
                if (!byName.TryGetValue(type.Name, out List<OdinType> list))
                {
                    list = new List<OdinType>();
                    byName.Add(type.Name, list);
                }

                list.Add(type);
                if (type.Name.EndsWith("Attribute", StringComparison.Ordinal))
                {
                    attributeNamespaces.Add(type.Namespace);
                }
            }
        }
    }
}