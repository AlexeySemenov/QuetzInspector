using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>The YAML key a reference was found under, kept for the first occurrence of each distinct reference.</summary>
    internal enum YamlReferenceContext : byte
    {
        Field,
        ListItem,
        Script,
        SourcePrefab,
        CorrespondingSource,
        ModificationTarget,
        ModificationValue,
        AddedTarget
    }

    /// <summary>A distinct (guid, fileID) reference of one file, with its first line and how often it occurs.</summary>
    internal struct YamlCrossReference
    {
        public AssetGuid Guid;
        public long FileId;
        public int Line;
        public int Count;
        public YamlReferenceContext Context;
    }

    /// <summary>A reference without a guid whose fileID is no anchor of its file.</summary>
    internal struct YamlLocalMiss
    {
        public long FileId;
        public int Line;
        public int Count;
    }

    /// <summary>A PrefabInstance object of a file and the prefab it instantiates.</summary>
    internal readonly struct YamlPrefabInstance
    {
        public YamlPrefabInstance(long anchor, AssetGuid source)
        {
            Anchor = anchor;
            Source = source;
        }

        public long Anchor { get; }

        public AssetGuid Source { get; }
    }

    /// <summary>A distinct type name of one file.</summary>
    internal sealed class YamlTypeOccurrence
    {
        public string Kind;
        public string Name;
        public int Count;
        public int Line;
    }

    /// <summary>What scanning one file found. IsYaml is false for a file without the %YAML header, which is not read further.</summary>
    internal sealed class YamlFileResult
    {
        public string Path;
        public bool IsYaml;
        public string Error;
        public string Hash = string.Empty;
        public long Length;
        public bool HasMonoBehaviour;

        /// <summary>The sorted anchors (fileIDs) of the file's objects; null for scenes, which are referenced only as a whole.</summary>
        public long[] Anchors;

        public YamlPrefabInstance[] Instances = Array.Empty<YamlPrefabInstance>();
        public YamlCrossReference[] CrossReferences = Array.Empty<YamlCrossReference>();
        public YamlLocalMiss[] LocalMisses = Array.Empty<YamlLocalMiss>();
        public List<YamlTypeOccurrence> Types = new List<YamlTypeOccurrence>();
        public long References;
        public long LocalReferences;
        public long CrossReferenceCount;
        public long BuiltinReferences;
        public int TruncatedLines;
    }

    /// <summary>
    /// Streams one Unity text YAML file line by line and collects what the audit and the asset scan need: object anchors, prefab
    /// instances, every {fileID[, guid]} reference (also when Unity wraps it onto the next line), managed-reference types, Mace
    /// typeReference strings (also wrapped, quoted and in prefab overrides) and m_EditorClassIdentifier values. One scanner per
    /// thread; it reuses its buffers between files and allocates strings only for type names.
    /// </summary>
    internal sealed class YamlScanner : IDisposable
    {
        public const int MonoBehaviourClass = 114;
        public const int PrefabInstanceClass = 1001;

        private const int ProbeLength = 16;

        private static readonly byte[] DocumentToken = AuditBytes.Ascii("--- ");
        private static readonly byte[] UnityTagToken = AuditBytes.Ascii("!u!");
        private static readonly byte[] StrippedToken = AuditBytes.Ascii(" stripped");
        private static readonly byte[] FileIdToken = AuditBytes.Ascii("{fileID:");
        private static readonly byte[] GuidToken = AuditBytes.Ascii("guid:");
        private static readonly byte[] ManagedTypeToken = AuditBytes.Ascii("type: {class:");
        private static readonly byte[] ClassToken = AuditBytes.Ascii("class:");
        private static readonly byte[] NamespaceSeparator = AuditBytes.Ascii(", ns:");
        private static readonly byte[] AssemblySeparator = AuditBytes.Ascii(", asm:");
        private static readonly byte[] TypeReferenceKey = AuditBytes.Ascii("typeReference:");
        private static readonly byte[] ClassIdentifierKey = AuditBytes.Ascii("m_EditorClassIdentifier:");
        private static readonly byte[] PropertyPathKey = AuditBytes.Ascii("propertyPath:");
        private static readonly byte[] ValueKey = AuditBytes.Ascii("value:");
        private static readonly byte[] TypeReferenceSuffix = AuditBytes.Ascii("typeReference");
        private static readonly byte[] ManagedReferencesPrefix = AuditBytes.Ascii("managedReferences[");
        private static readonly byte[] ScriptKey = AuditBytes.Ascii("m_Script:");
        private static readonly byte[] SourcePrefabKey = AuditBytes.Ascii("m_SourcePrefab:");
        private static readonly byte[] CorrespondingSourceKey = AuditBytes.Ascii("m_CorrespondingSourceObject:");
        private static readonly byte[] TargetKey = AuditBytes.Ascii("target:");
        private static readonly byte[] ObjectReferenceKey = AuditBytes.Ascii("objectReference:");
        private static readonly byte[] AddedTargetKey = AuditBytes.Ascii("targetCorrespondingSourceObject:");

        private readonly YamlLineReader reader = new YamlLineReader();
        private readonly SHA256 sha;
        private readonly byte[] probe = new byte[ProbeLength];
        private readonly Dictionary<CrossKey, int> crossIndex = new Dictionary<CrossKey, int>();
        private readonly Dictionary<long, int> missIndex = new Dictionary<long, int>();
        private readonly List<YamlLocalMiss> misses = new List<YamlLocalMiss>();
        private readonly List<YamlPrefabInstance> instances = new List<YamlPrefabInstance>();
        private readonly Dictionary<(string, string), YamlTypeOccurrence> typeIndex = new Dictionary<(string, string), YamlTypeOccurrence>();
        private readonly List<YamlTypeOccurrence> types = new List<YamlTypeOccurrence>();
        private readonly StringBuilder scalar = new StringBuilder();

        private long[] anchors = new long[1024];
        private int anchorCount;
        private long[] localIds = new long[4096];
        private int[] localLines = new int[4096];
        private int localCount;
        private YamlCrossReference[] cross = new YamlCrossReference[256];
        private int crossCount;
        private byte[] flow = new byte[512];
        private int flowLength;

        private long references;
        private long localReferences;
        private long crossReferenceCount;
        private long builtinReferences;
        private int truncatedLines;
        private int currentClass;
        private long currentAnchor;
        private bool hasMonoBehaviour;
        private PropertyPathKind modificationPath;

        private string scalarKind;
        private int scalarKeyColumn;
        private byte scalarQuote;
        private bool scalarJoin;
        private int scalarLine;

        private FlowKind flowKind;
        private int flowIndent;
        private int flowLine;
        private YamlReferenceContext flowContext;

        public YamlScanner(bool hashFiles)
        {
            sha = hashFiles ? SHA256.Create() : null;
        }

        private enum PropertyPathKind
        {
            None,
            TypeReference,
            ManagedReference
        }

        private enum FlowKind
        {
            None,
            Reference,
            ManagedType
        }

        /// <summary>Scans a file; read failures end up in the result's Error, never as exceptions.</summary>
        public YamlFileResult Scan(string absolutePath, string path, bool keepAnchors)
        {
            YamlFileResult result = new YamlFileResult { Path = path };
            try
            {
                using (FileStream stream = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1, FileOptions.SequentialScan))
                {
                    int probed = 0;
                    int count;
                    while (probed < ProbeLength && (count = stream.Read(probe, probed, ProbeLength - probed)) > 0)
                    {
                        probed += count;
                    }

                    if (!AuditBytes.IsYamlHeader(probe, probed))
                    {
                        return result;
                    }

                    result.IsYaml = true;
                    Reset();
                    reader.Open(stream, sha, probe, probed);
                    int line = 0;
                    while (reader.ReadLine(out int lineStart, out int lineLength, out bool truncated))
                    {
                        line++;
                        if (truncated)
                        {
                            truncatedLines++;
                        }

                        ProcessLine(reader.Buffer, lineStart, lineStart + lineLength, line);
                    }

                    CompleteFlow();
                    CompleteScalar();
                    result.Hash = reader.Finish();
                    result.Length = reader.Length;
                }
            }
            catch (Exception exception) when (AuditProjectFiles.IsFileError(exception))
            {
                result.Error = exception.Message;
                return result;
            }

            Complete(result, keepAnchors);
            return result;
        }

        public void Dispose()
        {
            sha?.Dispose();
        }

        private void Reset()
        {
            anchorCount = 0;
            localCount = 0;
            crossCount = 0;
            crossIndex.Clear();
            instances.Clear();
            typeIndex.Clear();
            types.Clear();
            references = 0L;
            localReferences = 0L;
            crossReferenceCount = 0L;
            builtinReferences = 0L;
            truncatedLines = 0;
            currentClass = -1;
            currentAnchor = 0L;
            hasMonoBehaviour = false;
            modificationPath = PropertyPathKind.None;
            scalarKind = null;
            flowKind = FlowKind.None;
        }

        private void ProcessLine(byte[] bytes, int start, int end, int line)
        {
            int at = AuditBytes.SkipSpaces(bytes, start, end);
            int indent = at - start;
            bool blank = at >= end;

            if (flowKind != FlowKind.None)
            {
                if (!blank && indent > flowIndent)
                {
                    int close = AuditBytes.IndexOf(bytes, (byte)'}', at, end);
                    AppendFlow((byte)' ');
                    AppendFlow(bytes, at, close >= 0 ? close + 1 : end);
                    if (close >= 0)
                    {
                        CompleteFlow();
                        ScanReferences(bytes, close + 1, end, line, YamlReferenceContext.Field, flowIndent);
                    }

                    return;
                }

                CompleteFlow();
            }

            if (scalarKind != null)
            {
                // A line indented no deeper than the key ends the scalar, quoted or not, so a broken quote cannot swallow the file.
                if (scalarQuote != 0 && (blank || indent > scalarKeyColumn))
                {
                    if (!scalarJoin)
                    {
                        scalar.Append(' ');
                    }

                    scalarJoin = false;
                    if (!blank)
                    {
                        ContinueQuoted(bytes, at, AuditBytes.TrimEnd(bytes, at, end));
                    }

                    return;
                }

                if (scalarQuote == 0 && !blank && indent > scalarKeyColumn)
                {
                    scalar.Append(' ');
                    AppendUtf8(bytes, at, AuditBytes.TrimEnd(bytes, at, end));
                    return;
                }

                CompleteScalar();
            }

            if (blank)
            {
                return;
            }

            if (indent == 0)
            {
                if (bytes[at] == (byte)'%')
                {
                    return;
                }

                if (AuditBytes.StartsWith(bytes, at, end, DocumentToken))
                {
                    ParseDocument(bytes, at + DocumentToken.Length, end);
                    return;
                }
            }

            int key = at;
            bool listItem = false;
            if (bytes[key] == (byte)'-' && key + 1 < end && bytes[key + 1] == (byte)' ')
            {
                listItem = true;
                key = AuditBytes.SkipSpaces(bytes, key + 2, end);
                if (key >= end)
                {
                    return;
                }
            }

            int keyColumn = key - start;
            if (AuditBytes.StartsWith(bytes, key, end, ManagedTypeToken))
            {
                int brace = key + ManagedTypeToken.Length - ClassToken.Length - 1;
                int close = AuditBytes.IndexOf(bytes, (byte)'}', brace, end);
                if (close >= 0)
                {
                    ParseManagedType(bytes, brace, close, line);
                }
                else
                {
                    BeginFlow(FlowKind.ManagedType, bytes, brace, end, indent, line, YamlReferenceContext.Field);
                }

                return;
            }

            if (IsKey(bytes, key, end, TypeReferenceKey))
            {
                BeginScalar(AuditTypeKinds.TypeReference, keyColumn, bytes, key + TypeReferenceKey.Length, end, line);
                return;
            }

            if (IsKey(bytes, key, end, ClassIdentifierKey))
            {
                BeginScalar(AuditTypeKinds.ClassIdentifier, keyColumn, bytes, key + ClassIdentifierKey.Length, end, line);
                return;
            }

            if (IsKey(bytes, key, end, PropertyPathKey))
            {
                modificationPath = ClassifyPropertyPath(bytes, key + PropertyPathKey.Length, end);
                return;
            }

            if (modificationPath != PropertyPathKind.None && IsKey(bytes, key, end, ValueKey))
            {
                string kind = modificationPath == PropertyPathKind.TypeReference ? AuditTypeKinds.TypeReference : AuditTypeKinds.ManagedReference;
                modificationPath = PropertyPathKind.None;
                BeginScalar(kind, keyColumn, bytes, key + ValueKey.Length, end, line);
                return;
            }

            YamlReferenceContext context = listItem && bytes[key] == (byte)'{' ? YamlReferenceContext.ListItem : ContextOf(bytes, key, end);
            ScanReferences(bytes, key, end, line, context, indent);
        }

        // "--- !u!<class> &<anchor>[ stripped]"
        private void ParseDocument(byte[] bytes, int at, int end)
        {
            currentClass = -1;
            currentAnchor = 0L;
            modificationPath = PropertyPathKind.None;
            if (!AuditBytes.StartsWith(bytes, at, end, UnityTagToken))
            {
                return;
            }

            at += UnityTagToken.Length;
            if (!AuditBytes.TryParseInt(bytes, ref at, end, out int classId))
            {
                return;
            }

            currentClass = classId;
            int ampersand = AuditBytes.IndexOf(bytes, (byte)'&', at, end);
            if (ampersand < 0)
            {
                return;
            }

            at = ampersand + 1;
            if (!AuditBytes.TryParseLong(bytes, ref at, end, out long anchor))
            {
                return;
            }

            currentAnchor = anchor;
            AddAnchor(anchor);
            bool stripped = AuditBytes.StartsWith(bytes, at, end, StrippedToken);
            if (classId == MonoBehaviourClass && !stripped)
            {
                hasMonoBehaviour = true;
            }
        }

        private void ScanReferences(byte[] bytes, int from, int end, int line, YamlReferenceContext context, int lineIndent)
        {
            int at = from;
            while (at < end)
            {
                int open = AuditBytes.IndexOf(bytes, at, end, FileIdToken);
                if (open < 0)
                {
                    return;
                }

                int close = AuditBytes.IndexOf(bytes, (byte)'}', open, end);
                if (close < 0)
                {
                    BeginFlow(FlowKind.Reference, bytes, open, end, lineIndent, line, context);
                    return;
                }

                ParseReference(bytes, open, close, line, context);
                at = close + 1;
            }
        }

        // "{fileID: N[, guid: G[, type: T]]}" between open and close (the '}' or the end of what was collected).
        private void ParseReference(byte[] bytes, int open, int close, int line, YamlReferenceContext context)
        {
            int at = AuditBytes.SkipSpaces(bytes, open + FileIdToken.Length, close);
            if (!AuditBytes.TryParseLong(bytes, ref at, close, out long fileId) || fileId == 0L)
            {
                return;
            }

            bool hasGuid = false;
            AssetGuid guid = default;
            at = AuditBytes.SkipSpaces(bytes, at, close);
            if (at < close && bytes[at] == (byte)',')
            {
                at = AuditBytes.SkipSpaces(bytes, at + 1, close);
                if (AuditBytes.StartsWith(bytes, at, close, GuidToken))
                {
                    at = AuditBytes.SkipSpaces(bytes, at + GuidToken.Length, close);
                    hasGuid = true;
                    AssetGuid.TryParse(bytes, at, close, out guid);
                }
            }

            references++;
            if (!hasGuid)
            {
                AddLocal(fileId, line);
                return;
            }

            if (guid.IsBuiltin)
            {
                builtinReferences++;
                return;
            }

            crossReferenceCount++;
            if (currentClass == PrefabInstanceClass && context == YamlReferenceContext.SourcePrefab)
            {
                instances.Add(new YamlPrefabInstance(currentAnchor, guid));
            }

            CrossKey crossKey = new CrossKey(guid, fileId);
            if (crossIndex.TryGetValue(crossKey, out int index))
            {
                cross[index].Count++;
                return;
            }

            if (crossCount == cross.Length)
            {
                Array.Resize(ref cross, cross.Length * 2);
            }

            cross[crossCount] = new YamlCrossReference { Guid = guid, FileId = fileId, Line = line, Count = 1, Context = context };
            crossIndex.Add(crossKey, crossCount);
            crossCount++;
        }

        // "{class: C, ns: N, asm: A}" between the brace and close; recorded as "A N.C", the form prefab overrides use.
        private void ParseManagedType(byte[] bytes, int brace, int close, int line)
        {
            int at = AuditBytes.SkipSpaces(bytes, brace + 1, close);
            if (!AuditBytes.StartsWith(bytes, at, close, ClassToken))
            {
                return;
            }

            int classStart = at + ClassToken.Length;
            int ns = AuditBytes.IndexOf(bytes, classStart, close, NamespaceSeparator);
            if (ns < 0)
            {
                return;
            }

            int asm = AuditBytes.IndexOf(bytes, ns + NamespaceSeparator.Length, close, AssemblySeparator);
            if (asm < 0)
            {
                return;
            }

            string className = Unquote(bytes, classStart, ns);
            if (className.Length == 0)
            {
                return;
            }

            string namespaceName = Unquote(bytes, ns + NamespaceSeparator.Length, asm);
            string assemblyName = Unquote(bytes, asm + AssemblySeparator.Length, close);
            string typeName = namespaceName.Length > 0 ? namespaceName + "." + className : className;
            RecordType(AuditTypeKinds.ManagedReference, assemblyName + " " + typeName, line);
        }

        private void BeginScalar(string kind, int keyColumn, byte[] bytes, int valueStart, int end, int line)
        {
            int at = AuditBytes.SkipSpaces(bytes, valueStart, end);
            int valueEnd = AuditBytes.TrimEnd(bytes, at, end);
            if (at >= valueEnd)
            {
                return;
            }

            scalar.Clear();
            scalarKind = kind;
            scalarKeyColumn = keyColumn;
            scalarLine = line;
            scalarJoin = false;
            byte first = bytes[at];
            if (first == (byte)'\'' || first == (byte)'"')
            {
                scalarQuote = first;
                ContinueQuoted(bytes, at + 1, valueEnd);
            }
            else
            {
                scalarQuote = 0;
                AppendUtf8(bytes, at, valueEnd);
            }
        }

        // Reads a quoted scalar up to its closing quote; a line that ends inside the quotes leaves the scalar pending.
        private void ContinueQuoted(byte[] bytes, int at, int end)
        {
            int segment = at;
            while (at < end)
            {
                byte b = bytes[at];
                if (scalarQuote == (byte)'\'' && b == (byte)'\'')
                {
                    if (at + 1 < end && bytes[at + 1] == (byte)'\'')
                    {
                        AppendUtf8(bytes, segment, at + 1);
                        at += 2;
                        segment = at;
                        continue;
                    }

                    AppendUtf8(bytes, segment, at);
                    CompleteScalar();
                    return;
                }

                if (scalarQuote == (byte)'"' && b == (byte)'\\')
                {
                    AppendUtf8(bytes, segment, at);
                    if (at + 1 >= end)
                    {
                        scalarJoin = true;
                        return;
                    }

                    AppendEscape(bytes[at + 1]);
                    at += 2;
                    segment = at;
                    continue;
                }

                if (scalarQuote == (byte)'"' && b == (byte)'"')
                {
                    AppendUtf8(bytes, segment, at);
                    CompleteScalar();
                    return;
                }

                at++;
            }

            AppendUtf8(bytes, segment, end);
        }

        private void AppendEscape(byte escaped)
        {
            switch (escaped)
            {
                case (byte)'n':
                    scalar.Append('\n');
                    break;
                case (byte)'t':
                    scalar.Append('\t');
                    break;
                default:
                    scalar.Append((char)escaped);
                    break;
            }
        }

        private void CompleteScalar()
        {
            if (scalarKind == null)
            {
                return;
            }

            string kind = scalarKind;
            scalarKind = null;
            RecordType(kind, scalar.ToString().Trim(), scalarLine);
        }

        private void BeginFlow(FlowKind kind, byte[] bytes, int from, int end, int lineIndent, int line, YamlReferenceContext context)
        {
            flowKind = kind;
            flowIndent = lineIndent;
            flowLine = line;
            flowContext = context;
            flowLength = 0;
            AppendFlow(bytes, from, end);
        }

        private void AppendFlow(byte value)
        {
            if (flowLength == flow.Length)
            {
                Array.Resize(ref flow, flow.Length * 2);
            }

            flow[flowLength++] = value;
        }

        private void AppendFlow(byte[] bytes, int from, int end)
        {
            int count = end - from;
            if (count <= 0)
            {
                return;
            }

            if (flowLength + count > flow.Length)
            {
                Array.Resize(ref flow, Math.Max(flow.Length * 2, flowLength + count));
            }

            Buffer.BlockCopy(bytes, from, flow, flowLength, count);
            flowLength += count;
        }

        // Parses what a wrapped flow mapping collected, up to its '}' or, when the mapping never closed, to the end.
        private void CompleteFlow()
        {
            if (flowKind == FlowKind.None)
            {
                return;
            }

            FlowKind kind = flowKind;
            flowKind = FlowKind.None;
            int close = AuditBytes.IndexOf(flow, (byte)'}', 0, flowLength);
            if (close < 0)
            {
                close = flowLength;
            }

            if (kind == FlowKind.Reference)
            {
                ParseReference(flow, 0, close, flowLine, flowContext);
            }
            else
            {
                ParseManagedType(flow, 0, close, flowLine);
            }
        }

        private void RecordType(string kind, string name, int line)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            if (typeIndex.TryGetValue((kind, name), out YamlTypeOccurrence occurrence))
            {
                occurrence.Count++;
                return;
            }

            occurrence = new YamlTypeOccurrence { Kind = kind, Name = name, Count = 1, Line = line };
            typeIndex.Add((kind, name), occurrence);
            types.Add(occurrence);
        }

        private void AddAnchor(long anchor)
        {
            if (anchorCount == anchors.Length)
            {
                Array.Resize(ref anchors, anchors.Length * 2);
            }

            anchors[anchorCount++] = anchor;
        }

        private void AddLocal(long fileId, int line)
        {
            localReferences++;
            if (localCount == localIds.Length)
            {
                Array.Resize(ref localIds, localIds.Length * 2);
                Array.Resize(ref localLines, localLines.Length * 2);
            }

            localIds[localCount] = fileId;
            localLines[localCount] = line;
            localCount++;
        }

        private void Complete(YamlFileResult result, bool keepAnchors)
        {
            Array.Sort(anchors, 0, anchorCount);
            int unique = 0;
            for (int i = 0; i < anchorCount; i++)
            {
                if (unique == 0 || anchors[unique - 1] != anchors[i])
                {
                    anchors[unique++] = anchors[i];
                }
            }

            missIndex.Clear();
            misses.Clear();
            for (int i = 0; i < localCount; i++)
            {
                long id = localIds[i];
                if (Array.BinarySearch(anchors, 0, unique, id) >= 0)
                {
                    continue;
                }

                if (missIndex.TryGetValue(id, out int index))
                {
                    YamlLocalMiss miss = misses[index];
                    miss.Count++;
                    misses[index] = miss;
                    continue;
                }

                missIndex.Add(id, misses.Count);
                misses.Add(new YamlLocalMiss { FileId = id, Line = localLines[i], Count = 1 });
            }

            if (keepAnchors)
            {
                result.Anchors = new long[unique];
                Array.Copy(anchors, result.Anchors, unique);
            }

            result.HasMonoBehaviour = hasMonoBehaviour;
            result.Instances = instances.ToArray();
            result.CrossReferences = new YamlCrossReference[crossCount];
            Array.Copy(cross, result.CrossReferences, crossCount);
            result.LocalMisses = misses.ToArray();
            result.Types = new List<YamlTypeOccurrence>(types);
            result.References = references;
            result.LocalReferences = localReferences;
            result.CrossReferenceCount = crossReferenceCount;
            result.BuiltinReferences = builtinReferences;
            result.TruncatedLines = truncatedLines;
        }

        private void AppendUtf8(byte[] bytes, int from, int end)
        {
            if (end > from)
            {
                scalar.Append(Encoding.UTF8.GetString(bytes, from, end - from));
            }
        }

        private static string Unquote(byte[] bytes, int from, int end)
        {
            from = AuditBytes.SkipSpaces(bytes, from, end);
            end = AuditBytes.TrimEnd(bytes, from, end);
            if (end - from >= 2 && (bytes[from] == (byte)'\'' || bytes[from] == (byte)'"') && bytes[end - 1] == bytes[from])
            {
                from++;
                end--;
            }

            return end > from ? Encoding.UTF8.GetString(bytes, from, end - from) : string.Empty;
        }

        private static bool IsKey(byte[] bytes, int at, int end, byte[] key)
        {
            int after = at + key.Length;
            return AuditBytes.StartsWith(bytes, at, end, key) && (after == end || bytes[after] == (byte)' ');
        }

        private static PropertyPathKind ClassifyPropertyPath(byte[] bytes, int from, int end)
        {
            int at = AuditBytes.SkipSpaces(bytes, from, end);
            int valueEnd = AuditBytes.TrimEnd(bytes, at, end);
            if (AuditBytes.EndsWith(bytes, at, valueEnd, TypeReferenceSuffix))
            {
                return PropertyPathKind.TypeReference;
            }

            if (AuditBytes.StartsWith(bytes, at, valueEnd, ManagedReferencesPrefix) && valueEnd > at && bytes[valueEnd - 1] == (byte)']' &&
                AuditBytes.IndexOf(bytes, (byte)'.', at, valueEnd) < 0)
            {
                return PropertyPathKind.ManagedReference;
            }

            return PropertyPathKind.None;
        }

        private static YamlReferenceContext ContextOf(byte[] bytes, int key, int end)
        {
            if (AuditBytes.StartsWith(bytes, key, end, ScriptKey))
            {
                return YamlReferenceContext.Script;
            }

            if (AuditBytes.StartsWith(bytes, key, end, SourcePrefabKey))
            {
                return YamlReferenceContext.SourcePrefab;
            }

            if (AuditBytes.StartsWith(bytes, key, end, CorrespondingSourceKey))
            {
                return YamlReferenceContext.CorrespondingSource;
            }

            if (AuditBytes.StartsWith(bytes, key, end, TargetKey))
            {
                return YamlReferenceContext.ModificationTarget;
            }

            if (AuditBytes.StartsWith(bytes, key, end, ObjectReferenceKey))
            {
                return YamlReferenceContext.ModificationValue;
            }

            if (AuditBytes.StartsWith(bytes, key, end, AddedTargetKey))
            {
                return YamlReferenceContext.AddedTarget;
            }

            return YamlReferenceContext.Field;
        }

        private readonly struct CrossKey : IEquatable<CrossKey>
        {
            private readonly AssetGuid guid;
            private readonly long fileId;

            public CrossKey(AssetGuid guid, long fileId)
            {
                this.guid = guid;
                this.fileId = fileId;
            }

            public bool Equals(CrossKey other)
            {
                return fileId == other.fileId && guid.Equals(other.guid);
            }

            public override bool Equals(object obj)
            {
                return obj is CrossKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                return guid.GetHashCode() ^ (fileId.GetHashCode() * 397);
            }
        }
    }
}