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
    /// not a text-serialized asset has no located slot, nor has a field renamed since its file was saved. The text is the state at the last save,
    /// so each located slot keeps its missing id and follows Quetz's own writes until the file is written again (an undo or a redo reads the file
    /// again): a type picked for a slot forgets it, and so does a list operation that removes its element or changes its index (a move, an insert
    /// or a remove before it): Unity keeps a missing type's data only in a slot that stays where it was, and the next save writes null in its
    /// place (Decisions.md, D18). A slot whose id Unity no longer reports missing is dropped.
    /// </summary>
    internal sealed class MissingTypes
    {
        private static readonly Dictionary<string, CachedFile> files = new Dictionary<string, CachedFile>();

        private Located[] slots = Array.Empty<Located>();

        /// <summary>Whether any target has a located slot.</summary>
        public bool Any { get; private set; }

        /// <summary>
        /// Reads the targets' missing types again; a target whose file was not written since keeps its slots as Quetz's writes left them, unless
        /// <paramref name="reread"/> (after an undo or a redo, which may bring a slot's data back): then the file is read again.
        /// </summary>
        public void Refresh(QuetzPropertyTree tree, bool reread)
        {
            Object[] targets = tree.Targets;
            if (slots.Length != targets.Length)
            {
                slots = new Located[targets.Length];
            }

            for (int i = 0; i < targets.Length; i++)
            {
                slots[i] = Locate(targets[i], reread ? null : slots[i]);
            }

            UpdateAny();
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

            return slots[target].ByPath.TryGetValue(propertyPath, out Slot slot) ? slot.Message : null;
        }

        /// <summary>
        /// Whether the property at <paramref name="propertyPath"/> of target <paramref name="target"/> (<paramref name="inspected"/>) holds, or may
        /// hold, a reference of a missing type: a located slot is it or lies inside it, or it holds a null reference
        /// (<paramref name="holdsNull"/>) while some missing reference of the target has no located slot (an object without a text file, a slot an
        /// operation moved, a list renamed since its file was saved), which reads as null too.
        /// </summary>
        public bool MayHoldMissing(int target, Object inspected, string propertyPath, bool holdsNull)
        {
            if (!SerializationUtility.HasManagedReferencesWithMissingTypes(inspected))
            {
                return false;
            }

            HashSet<long> located = new HashSet<long>();
            if (target < slots.Length && slots[target] != null)
            {
                string inside = propertyPath + ".";
                foreach (KeyValuePair<string, Slot> pair in slots[target].ByPath)
                {
                    if (pair.Key == propertyPath || pair.Key.StartsWith(inside, StringComparison.Ordinal))
                    {
                        return true;
                    }

                    located.Add(pair.Value.Rid);
                }

                located.ExceptWith(slots[target].Misplaced);
            }

            if (!holdsNull)
            {
                return false;
            }

            foreach (ManagedReferenceMissingType missing in SerializationUtility.GetManagedReferencesWithMissingTypes(inspected))
            {
                if (!located.Contains(missing.referenceId))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Quetz wrote a picked type into the reference at <paramref name="propertyPath"/> on every target: it and the slots inside it hold no missing type.</summary>
        public void ForgetSlot(string propertyPath)
        {
            if (!Any || propertyPath == null)
            {
                return;
            }

            string inside = propertyPath + ".";
            Rewrite(path => path == propertyPath || path.StartsWith(inside, StringComparison.Ordinal) ? null : path);
        }

        /// <summary>Quetz removed element <paramref name="index"/> of the list at <paramref name="listPath"/> on every target: it and every later one lose theirs.</summary>
        public void RemoveElement(string listPath, int index)
        {
            DropElements(listPath, k => k >= index);
        }

        /// <summary>Quetz inserted an element at <paramref name="index"/> of the list at <paramref name="listPath"/> on every target: the elements it moved lose theirs.</summary>
        public void InsertElement(string listPath, int index)
        {
            DropElements(listPath, k => k >= index);
        }

        /// <summary>Quetz moved element <paramref name="from"/> of the list at <paramref name="listPath"/> to <paramref name="to"/>: every element between loses its slots.</summary>
        public void MoveElement(string listPath, int from, int to)
        {
            int low = Math.Min(from, to);
            int high = Math.Max(from, to);
            DropElements(listPath, k => k >= low && k <= high);
        }

        /// <summary>Quetz cut the list at <paramref name="listPath"/> to <paramref name="size"/> elements on every target (Clear: 0).</summary>
        public void Truncate(string listPath, int size)
        {
            DropElements(listPath, k => k >= size);
        }

        /// <summary>Drops the slots inside the elements of a list whose index <paramref name="dropped"/> accepts.</summary>
        private void DropElements(string listPath, Func<int, bool> dropped)
        {
            if (!Any || listPath == null)
            {
                return;
            }

            string prefix = listPath + ".Array.data[";
            Rewrite(path =>
            {
                if (!path.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return path;
                }

                int close = path.IndexOf(']', prefix.Length);
                if (close < 0 || !int.TryParse(path.Substring(prefix.Length, close - prefix.Length), System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out int index))
                {
                    return path;
                }

                return dropped(index) ? null : path;
            });
        }

        /// <summary>Gives every located slot of every target the path <paramref name="rename"/> returns; null drops the slot.</summary>
        private void Rewrite(Func<string, string> rename)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                Located located = slots[i];
                if (located == null)
                {
                    continue;
                }

                Dictionary<string, Slot> moved = new Dictionary<string, Slot>(StringComparer.Ordinal);
                foreach (KeyValuePair<string, Slot> pair in located.ByPath)
                {
                    string path = rename(pair.Key);
                    if (path != null)
                    {
                        moved[path] = pair.Value;
                    }
                }

                located.ByPath = moved;
            }

            UpdateAny();
        }

        private void UpdateAny()
        {
            Any = false;
            for (int i = 0; i < slots.Length; i++)
            {
                Any |= slots[i] != null && slots[i].ByPath.Count > 0;
            }
        }

        /// <summary>"Missing type &lt;namespace.class&gt;, &lt;assembly&gt;: kept as is until another type is picked." (P4-C11).</summary>
        public static string Message(ManagedReferenceMissingType missing)
        {
            string type = string.IsNullOrEmpty(missing.namespaceName) ? missing.className : missing.namespaceName + "." + missing.className;
            return "Missing type " + type + ", " + missing.assemblyName + ": kept as is until another type is picked.";
        }

        /// <summary>
        /// The located slots of <paramref name="target"/>: <paramref name="previous"/>'s, less the ids no longer missing, while the file is the one
        /// they were read from; read from the file again otherwise.
        /// </summary>
        private static Located Locate(Object target, Located previous)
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

                if (previous != null && ReferenceEquals(previous.File, file))
                {
                    previous.KeepMissing(missing);
                    return previous;
                }

                Dictionary<string, Slot> found = new Dictionary<string, Slot>(StringComparer.Ordinal);
                Dictionary<long, List<string>> paths = null;
                foreach (ManagedReferenceMissingType entry in missing)
                {
                    string message = Message(entry);
                    foreach (TextSlot slot in file.Slots)
                    {
                        if (slot.Rid != entry.referenceId)
                        {
                            continue;
                        }

                        if (slot.OwnerIndex < 0)
                        {
                            found[slot.Path] = new Slot(entry.referenceId, message);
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
                                found[holder + "." + slot.Path] = new Slot(entry.referenceId, message);
                            }
                        }
                    }
                }

                HashSet<long> misplaced = DropMisplaced(target, found);
                return found.Count > 0 ? new Located(file, found, misplaced) : null;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                InvokeGuard.LogOnce("missing-types:" + target.GetType().FullName, "the missing managed-reference types of " + target.name + " could not be read (" + InvokeGuard.Describe(exception) + ").");
                return null;
            }
        }

        /// <summary>
        /// Drops the slots that are not a null reference on the target: the text names fields and elements as they were at the last save. Their ids,
        /// returned here, then count as not located, also when another slot holds the same one.
        /// </summary>
        private static HashSet<long> DropMisplaced(Object target, Dictionary<string, Slot> found)
        {
            HashSet<long> misplaced = new HashSet<long>();
            if (found.Count == 0)
            {
                return misplaced;
            }

            using (SerializedObject serializedObject = new SerializedObject(target))
            {
                foreach (string path in new List<string>(found.Keys))
                {
                    SerializedProperty slot = serializedObject.FindProperty(path);
                    if (slot == null || slot.propertyType != SerializedPropertyType.ManagedReference || slot.managedReferenceId >= 0)
                    {
                        misplaced.Add(found[path].Rid);
                        found.Remove(path);
                    }
                }
            }

            return misplaced;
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

        /// <summary>A located slot: the missing id it holds and the message of its box.</summary>
        private readonly struct Slot
        {
            public readonly long Rid;
            public readonly string Message;

            public Slot(long rid, string message)
            {
                Rid = rid;
                Message = message;
            }
        }

        /// <summary>One target's located slots by their current path, and the parsed file they were read from.</summary>
        private sealed class Located
        {
            public readonly CachedFile File;

            /// <summary>The missing ids that some slot of the text holds at a path that leads nowhere on the target.</summary>
            public readonly HashSet<long> Misplaced;

            public Dictionary<string, Slot> ByPath;

            public Located(CachedFile file, Dictionary<string, Slot> byPath, HashSet<long> misplaced)
            {
                File = file;
                ByPath = byPath;
                Misplaced = misplaced;
            }

            /// <summary>Drops the slots whose id is not among <paramref name="missing"/> any more.</summary>
            public void KeepMissing(ManagedReferenceMissingType[] missing)
            {
                List<string> gone = null;
                foreach (KeyValuePair<string, Slot> pair in ByPath)
                {
                    bool still = false;
                    for (int i = 0; i < missing.Length && !still; i++)
                    {
                        still = missing[i].referenceId == pair.Value.Rid;
                    }

                    if (!still)
                    {
                        gone = gone ?? new List<string>();
                        gone.Add(pair.Key);
                    }
                }

                if (gone == null)
                {
                    return;
                }

                foreach (string path in gone)
                {
                    ByPath.Remove(path);
                }
            }
        }

        /// <summary>A managed-reference slot in the text: its path (SerializedProperty form), its id, and the registry entry whose data holds it (-1: a field).</summary>
        private readonly struct TextSlot
        {
            public readonly string Path;
            public readonly long Rid;
            public readonly int OwnerIndex;

            public TextSlot(string path, long rid, int ownerIndex)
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
            public readonly List<TextSlot> Slots = new List<TextSlot>();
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
                    Slots.Add(new TextSlot(path, rid, -1));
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
                    Slots.Add(new TextSlot(path.Substring(close + EntryData.Length), rid, entry));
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