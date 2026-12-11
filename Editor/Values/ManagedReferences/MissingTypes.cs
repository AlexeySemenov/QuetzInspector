using System;
using System.Collections.Generic;
using System.IO;
using PD.QuetzInspector.Editor.Resolvers;
using UnityEditor;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Values.ManagedReferences
{
    /// <summary>
    /// A tree's snapshot of the managed references whose type no longer loads (Decisions.md, D18), per target, refreshed when the tree's dirty
    /// fingerprint moves; read only, nothing is cleared or written. Unity keeps such a reference's data but shows its slot as a null reference
    /// (SerializedProperty and JSON alike read id -2; Spikes.md, SP5), so the slot is located in the asset's text: the field or registry entry
    /// that holds the missing id, a slot inside another reference's data placed under every path that holds that reference. A target that is
    /// not a text-serialized asset has no located slot.
    /// </summary>
    internal sealed class MissingTypes
    {
        private static readonly Dictionary<string, CachedFile> files = new Dictionary<string, CachedFile>();

        private Dictionary<string, string>[] slots = Array.Empty<Dictionary<string, string>>();

        /// <summary>Whether any target has a located slot.</summary>
        public bool Any { get; private set; }

        /// <summary>Reads the targets' missing types again.</summary>
        public void Refresh(QuetzPropertyTree tree)
        {
            Object[] targets = tree.Targets;
            if (slots.Length != targets.Length)
            {
                slots = new Dictionary<string, string>[targets.Length];
            }

            Any = false;
            for (int i = 0; i < targets.Length; i++)
            {
                slots[i] = Locate(targets[i]);
                Any |= slots[i] != null;
            }
        }

        /// <summary>
        /// The message of the slot at <paramref name="propertyPath"/> (SerializedProperty form) of target <paramref name="target"/> when it holds
        /// a reference of a missing type, else null.
        /// </summary>
        public string MessageFor(int target, string propertyPath)
        {
            if (!Any || target < 0 || target >= slots.Length || slots[target] == null || propertyPath == null)
            {
                return null;
            }

            return slots[target].TryGetValue(propertyPath, out string message) ? message : null;
        }

        /// <summary>"Missing type &lt;namespace.class&gt;, &lt;assembly&gt;: kept as is until another type is picked." (P4-C11).</summary>
        public static string Message(ManagedReferenceMissingType missing)
        {
            string type = string.IsNullOrEmpty(missing.namespaceName) ? missing.className : missing.namespaceName + "." + missing.className;
            return "Missing type " + type + ", " + missing.assemblyName + ": kept as is until another type is picked.";
        }

        private static Dictionary<string, string> Locate(Object target)
        {
            if (target == null)
            {
                return null;
            }

            try
            {
                if (!SerializationUtility.HasManagedReferencesWithMissingTypes(target))
                {
                    return null;
                }

                ManagedReferenceMissingType[] missing = SerializationUtility.GetManagedReferencesWithMissingTypes(target);
                if (missing == null || missing.Length == 0 || !TryReadFile(target, out CachedFile file))
                {
                    return null;
                }

                Dictionary<string, string> found = new Dictionary<string, string>(StringComparer.Ordinal);
                Dictionary<long, List<string>> paths = null;
                foreach (ManagedReferenceMissingType entry in missing)
                {
                    string message = Message(entry);
                    foreach (Slot slot in file.Slots)
                    {
                        if (slot.Rid != entry.referenceId)
                        {
                            continue;
                        }

                        if (slot.OwnerIndex < 0)
                        {
                            found[slot.Path] = message;
                            continue;
                        }

                        // A slot inside another reference's data: under every path that holds that reference.
                        if (!file.EntryRids.TryGetValue(slot.OwnerIndex, out long owner))
                        {
                            continue;
                        }

                        paths = paths ?? PathsById(target);
                        if (paths.TryGetValue(owner, out List<string> holders))
                        {
                            foreach (string holder in holders)
                            {
                                found[holder + "." + slot.Path] = message;
                            }
                        }
                    }
                }

                return found.Count > 0 ? found : null;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                InvokeGuard.LogOnce("missing-types:" + target.GetType().FullName, "the missing managed-reference types of " + target.name + " could not be read (" + InvokeGuard.Describe(exception) + ").");
                return null;
            }
        }

        /// <summary>Every managed reference path of <paramref name="target"/> by its id.</summary>
        private static Dictionary<long, List<string>> PathsById(Object target)
        {
            Dictionary<long, List<string>> paths = new Dictionary<long, List<string>>();
            using (SerializedObject serializedObject = new SerializedObject(target))
            {
                SerializedProperty iterator = serializedObject.GetIterator();
                bool enter = true;
                while (iterator.Next(enter))
                {
                    enter = iterator.propertyType != SerializedPropertyType.String;
                    if (iterator.propertyType != SerializedPropertyType.ManagedReference || iterator.managedReferenceId < 0)
                    {
                        continue;
                    }

                    if (!paths.TryGetValue(iterator.managedReferenceId, out List<string> list))
                    {
                        list = new List<string>();
                        paths.Add(iterator.managedReferenceId, list);
                    }

                    list.Add(iterator.propertyPath);
                }
            }

            return paths;
        }

        /// <summary>The target's block of its asset file, parsed once per file write.</summary>
        private static bool TryReadFile(Object target, out CachedFile file)
        {
            file = null;
            string assetPath = AssetDatabase.GetAssetPath(target);
            if (string.IsNullOrEmpty(assetPath) || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(target, out string _, out long localId))
            {
                return false;
            }

            string fullPath = Path.GetFullPath(assetPath);
            if (!File.Exists(fullPath))
            {
                return false;
            }

            DateTime written = File.GetLastWriteTimeUtc(fullPath);
            string key = fullPath + "|" + localId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (files.TryGetValue(key, out file) && file.Written == written)
            {
                return true;
            }

            file = CachedFile.Parse(File.ReadAllLines(fullPath), localId, written);
            files[key] = file;
            return true;
        }

        /// <summary>A managed-reference slot in the text: its path (SerializedProperty form), its id, and the registry entry whose data holds it (-1: a field).</summary>
        private readonly struct Slot
        {
            public readonly string Path;
            public readonly long Rid;
            public readonly int OwnerIndex;

            public Slot(string path, long rid, int ownerIndex)
            {
                Path = path;
                Rid = rid;
                OwnerIndex = ownerIndex;
            }
        }

        /// <summary>
        /// The slots of one object's block of a Unity text asset: a walk over its block mappings and sequences (a sequence's items sit at its
        /// key's indent), every "rid:" line read as the slot of the mapping that holds it; a scalar's continuation lines are skipped.
        /// </summary>
        private sealed class CachedFile
        {
            private const string Registry = "references.RefIds.Array.data[";
            private const string EntryData = "].data.";

            public readonly DateTime Written;
            public readonly List<Slot> Slots = new List<Slot>();
            public readonly Dictionary<int, long> EntryRids = new Dictionary<int, long>();

            private CachedFile(DateTime written)
            {
                Written = written;
            }

            public static CachedFile Parse(string[] lines, long localId, DateTime written)
            {
                CachedFile file = new CachedFile(written);
                string anchor = "&" + localId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                int start = -1;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.StartsWith("--- ", StringComparison.Ordinal) && IsAnchor(line, anchor))
                    {
                        start = i + 1;
                        break;
                    }
                }

                if (start < 0)
                {
                    return file;
                }

                List<Frame> frames = new List<Frame>();
                int scalarIndent = int.MaxValue;
                for (int i = start; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.StartsWith("--- ", StringComparison.Ordinal))
                    {
                        break;
                    }

                    int indent = 0;
                    while (indent < line.Length && line[indent] == ' ')
                    {
                        indent++;
                    }

                    if (indent >= line.Length)
                    {
                        continue;
                    }

                    if (indent > scalarIndent)
                    {
                        // A multi-line scalar's continuation.
                        continue;
                    }

                    scalarIndent = int.MaxValue;
                    string content = line.Substring(indent);
                    if (indent == 0)
                    {
                        // The class line opens the object's root mapping.
                        frames.Clear();
                        frames.Add(new Frame(0, string.Empty, false));
                        continue;
                    }

                    if (frames.Count == 0)
                    {
                        continue;
                    }

                    if (content == "-" || content.StartsWith("- ", StringComparison.Ordinal))
                    {
                        while (frames.Count > 1 && (frames[frames.Count - 1].Indent > indent || frames[frames.Count - 1].IsItem && frames[frames.Count - 1].Indent == indent))
                        {
                            frames.RemoveAt(frames.Count - 1);
                        }

                        Frame owner = frames[frames.Count - 1];
                        int index = owner.Items++;
                        frames.Add(new Frame(indent, owner.Path + ".Array.data[" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]", true));
                        string rest = content.Length > 2 ? content.Substring(2) : string.Empty;
                        if (rest.Length > 0)
                        {
                            scalarIndent = file.Key(frames, indent + 2, rest) ? int.MaxValue : indent + 2;
                        }

                        continue;
                    }

                    scalarIndent = file.Key(frames, indent, content) ? int.MaxValue : indent;
                }

                return file;
            }

            /// <summary>A "key:" or "key: value" line at <paramref name="indent"/>; true when it opened a block (no scalar to skip after it).</summary>
            private bool Key(List<Frame> frames, int indent, string content)
            {
                int colon = KeyEnd(content);
                if (colon < 0)
                {
                    return false;
                }

                while (frames.Count > 1)
                {
                    Frame top = frames[frames.Count - 1];
                    if (top.IsItem ? top.Indent + 2 > indent : top.Indent >= indent)
                    {
                        frames.RemoveAt(frames.Count - 1);
                        continue;
                    }

                    break;
                }

                Frame parent = frames[frames.Count - 1];
                string key = content.Substring(0, colon);
                string value = colon + 1 < content.Length ? content.Substring(colon + 1).Trim() : string.Empty;
                if (value.Length == 0)
                {
                    frames.Add(new Frame(indent, parent.Path.Length == 0 ? key : parent.Path + "." + key, false));
                    return true;
                }

                if (key == "rid" && long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long rid))
                {
                    Record(parent.Path, rid);
                }

                return false;
            }

            private void Record(string path, long rid)
            {
                if (!path.StartsWith(Registry, StringComparison.Ordinal))
                {
                    Slots.Add(new Slot(path, rid, -1));
                    return;
                }

                int close = path.IndexOf(']', Registry.Length);
                if (close < 0 || !int.TryParse(path.Substring(Registry.Length, close - Registry.Length), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int entry))
                {
                    return;
                }

                if (close == path.Length - 1)
                {
                    // The registry entry's own id.
                    EntryRids[entry] = rid;
                    return;
                }

                if (string.CompareOrdinal(path, close, EntryData, 0, EntryData.Length) == 0)
                {
                    Slots.Add(new Slot(path.Substring(close + EntryData.Length), rid, entry));
                }
            }

            /// <summary>The colon ending a mapping key ("key: value" or "key:"), or -1 for a scalar, a flow collection or a quoted line.</summary>
            private static int KeyEnd(string content)
            {
                if (content.Length == 0 || content[0] == '"' || content[0] == '\'' || content[0] == '{' || content[0] == '[')
                {
                    return -1;
                }

                for (int i = 0; i < content.Length; i++)
                {
                    if (content[i] == ':' && (i == content.Length - 1 || content[i + 1] == ' '))
                    {
                        return i;
                    }
                }

                return -1;
            }

            private static bool IsAnchor(string header, string anchor)
            {
                int at = header.IndexOf(anchor, StringComparison.Ordinal);
                if (at < 0)
                {
                    return false;
                }

                int after = at + anchor.Length;
                return after == header.Length || header[after] == ' ';
            }
        }

        /// <summary>An open mapping (a key that opened a block) or sequence item while the text is walked.</summary>
        private sealed class Frame
        {
            public readonly int Indent;
            public readonly string Path;
            public readonly bool IsItem;
            public int Items;

            public Frame(int indent, string path, bool isItem)
            {
                Indent = indent;
                Path = path;
                IsItem = isItem;
            }
        }
    }
}