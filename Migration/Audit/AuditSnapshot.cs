using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.Analysis;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>What a capture covers. RemovedRoots are project folders the migration deletes, such as Assets/Plugins/Sirenix.</summary>
    internal sealed class AuditOptions
    {
        /// <summary>Loads prefabs, ScriptableObject assets and, with IncludeScenes, scenes to count what Unity itself reports missing.</summary>
        public bool LoadObjects { get; set; } = true;

        public bool IncludeScenes { get; set; } = true;

        public List<string> RemovedRoots { get; set; } = new List<string>();
    }

    /// <summary>
    /// One capture of the reference audit: the five levels the audit measures itself and the code level the caller fills. Public
    /// fields, so JsonUtility writes it.
    /// </summary>
    [Serializable]
    internal sealed class AuditSnapshot
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string project = string.Empty;
        public string unity = string.Empty;

        /// <summary>Filled by the caller.</summary>
        public string branch = string.Empty;

        /// <summary>Filled by the caller.</summary>
        public string head = string.Empty;

        public string generatedUtc = string.Empty;
        public long durationMilliseconds;
        public bool loadObjects;
        public bool includeScenes;
        public List<string> removedRoots = new List<string>();
        public AuditFilesSection files = new AuditFilesSection();
        public AuditReferencesSection references = new AuditReferencesSection();
        public AuditObjectsSection objects = new AuditObjectsSection();
        public AuditTypesSection types = new AuditTypesSection();
        public AuditDataSection data = new AuditDataSection();
        public AuditCodeSection code = new AuditCodeSection();

        /// <summary>What the capture itself reported; errors mean the snapshot is incomplete.</summary>
        public List<MigrationFinding> findings = new List<MigrationFinding>();

        /// <summary>Replaces the null members a file without them reads as.</summary>
        public void Repair()
        {
            project ??= string.Empty;
            unity ??= string.Empty;
            branch ??= string.Empty;
            head ??= string.Empty;
            generatedUtc ??= string.Empty;
            removedRoots ??= new List<string>();
            files ??= new AuditFilesSection();
            files.metas ??= new List<AuditMetaFile>();
            references ??= new AuditReferencesSection();
            references.unresolved ??= new List<AuditUnresolvedReference>();
            references.removedRootReferences ??= new List<AuditRemovedRootReference>();
            objects ??= new AuditObjectsSection();
            objects.files ??= new List<AuditObjectFile>();
            foreach (AuditObjectFile file in objects.files)
            {
                file.details ??= new List<string>();
            }

            types ??= new AuditTypesSection();
            types.names ??= new List<AuditTypeName>();
            data ??= new AuditDataSection();
            data.files ??= new List<AuditDataFile>();
            data.settings ??= new List<AuditDataFile>();
            code ??= new AuditCodeSection();
            code.attributes ??= new List<AttributeApplicationCount>();
            code.sirenixMentionLocations ??= new List<string>();
            code.compileMessages ??= new List<string>();
            findings ??= new List<MigrationFinding>();
        }
    }

    /// <summary>One .meta file: its project path, the guid it carries and the SHA-256 of its bytes.</summary>
    [Serializable]
    internal sealed class AuditMetaFile
    {
        public string path = string.Empty;
        public string guid = string.Empty;
        public string hash = string.Empty;
    }

    /// <summary>Files level: every .meta under Assets/ and the embedded packages.</summary>
    [Serializable]
    internal sealed class AuditFilesSection
    {
        public int count;

        /// <summary>The .meta files of registered, non-embedded packages, read for their guids only.</summary>
        public int packageMetas;

        public List<AuditMetaFile> metas = new List<AuditMetaFile>();
    }

    /// <summary>One distinct reference that does not resolve, with where it first occurs and how often.</summary>
    [Serializable]
    internal sealed class AuditUnresolvedReference
    {
        public string source = string.Empty;
        public int line;

        /// <summary>Empty for a reference without a guid.</summary>
        public string guid = string.Empty;

        public long fileID;
        public string reason = string.Empty;

        /// <summary>The YAML key of the first occurrence, such as m_Script or target.</summary>
        public string context = string.Empty;

        public int count;
    }

    /// <summary>One distinct reference from outside the removed roots to an asset inside them.</summary>
    [Serializable]
    internal sealed class AuditRemovedRootReference
    {
        public string source = string.Empty;
        public int line;
        public string guid = string.Empty;
        public long fileID;
        public string target = string.Empty;
        public int count;
    }

    /// <summary>YAML references level: every {fileID, guid} pair of every text YAML file outside the removed roots.</summary>
    [Serializable]
    internal sealed class AuditReferencesSection
    {
        public int yamlFiles;
        public long yamlBytes;
        public long references;
        public long localReferences;
        public long crossReferences;
        public long builtinReferences;

        /// <summary>Cross-file references whose fileID was checked against the target, not only its guid.</summary>
        public long fileIdChecked;

        /// <summary>Cross-file references to targets checked by guid only: models, textures, binary assets, folders.</summary>
        public long guidOnly;

        /// <summary>Lines longer than the scan buffer, of which only the start was read.</summary>
        public int truncatedLines;

        public int intoRemovedRoots;
        public List<AuditRemovedRootReference> removedRootReferences = new List<AuditRemovedRootReference>();
        public List<AuditUnresolvedReference> unresolved = new List<AuditUnresolvedReference>();
    }

    /// <summary>What loading one prefab, scene or ScriptableObject asset reported.</summary>
    [Serializable]
    internal sealed class AuditObjectFile
    {
        public string path = string.Empty;

        /// <summary>prefab, scene or asset.</summary>
        public string kind = string.Empty;

        public bool loaded;
        public int objects;
        public int missingScripts;
        public int missingReferences;
        public int missingTypes;
        public int missingPrefabs;

        /// <summary>The first few missing items, for people; not compared.</summary>
        public List<string> details = new List<string>();
    }

    /// <summary>Objects level: Unity's own view of missing scripts, references, managed-reference types and prefabs.</summary>
    [Serializable]
    internal sealed class AuditObjectsSection
    {
        public bool captured;
        public bool scenesIncluded;
        public int filesInspected;
        public int objectsInspected;
        public int loadFailures;
        public int missingScripts;
        public int missingReferences;
        public int missingTypes;
        public int missingPrefabs;
        public List<AuditObjectFile> files = new List<AuditObjectFile>();
    }

    /// <summary>One distinct type name found in YAML, whether it resolves in the loaded assemblies and whether it names Sirenix.</summary>
    [Serializable]
    internal sealed class AuditTypeName
    {
        public string kind = string.Empty;
        public string name = string.Empty;
        public bool resolved;
        public bool sirenix;
        public int count;
        public string firstPath = string.Empty;
        public int firstLine;
    }

    /// <summary>Types level: managed-reference types, Mace typeReference strings and m_EditorClassIdentifier values.</summary>
    [Serializable]
    internal sealed class AuditTypesSection
    {
        public int managedReferences;
        public int typeReferences;
        public int classIdentifiers;
        public int unresolved;
        public List<AuditTypeName> names = new List<AuditTypeName>();
    }

    /// <summary>One hashed text YAML file.</summary>
    [Serializable]
    internal sealed class AuditDataFile
    {
        public string path = string.Empty;
        public string hash = string.Empty;
        public long length;
    }

    /// <summary>
    /// Data level: the SHA-256 of every text YAML file under Assets/ and the embedded packages outside the removed roots. The
    /// ProjectSettings/ files are kept apart: the migration changes the defines there on purpose.
    /// </summary>
    [Serializable]
    internal sealed class AuditDataSection
    {
        public int count;
        public long bytes;
        public List<AuditDataFile> files = new List<AuditDataFile>();
        public List<AuditDataFile> settings = new List<AuditDataFile>();
    }

    /// <summary>
    /// Code level, filled by the caller after the capture: attribute applications by name (Odin and Quetz), Sirenix mentions left in
    /// project code and the compile errors of the last compilation.
    /// </summary>
    [Serializable]
    internal sealed class AuditCodeSection
    {
        public bool captured;
        public List<AttributeApplicationCount> attributes = new List<AttributeApplicationCount>();
        public int sirenixMentions;
        public List<string> sirenixMentionLocations = new List<string>();
        public int compileErrors;
        public List<string> compileMessages = new List<string>();
    }
}