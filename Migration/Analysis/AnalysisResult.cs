using System;
using System.Collections.Generic;
using PD.QuetzInspector.Migration.Context;
using PD.QuetzInspector.Migration.Rewrite;
using PD.QuetzInspector.Migration.State;

namespace PD.QuetzInspector.Migration.Analysis
{
    /// <summary>How often an attribute is applied, through Odin and through Quetz.</summary>
    [Serializable]
    internal sealed class AttributeApplicationCount
    {
        public string name;
        public int odin;
        public int quetz;
    }

    /// <summary>How many edits of one rule the plan holds.</summary>
    [Serializable]
    internal sealed class RuleCount
    {
        public string rule;
        public int count;
    }

    /// <summary>One edit of a planned file, for reports.</summary>
    [Serializable]
    internal sealed class PlannedEditRecord
    {
        public string rule;
        public int line;
        public string before;
        public string after;
    }

    /// <summary>One file of the plan with its hashes, layout facts and edits, for reports.</summary>
    [Serializable]
    internal sealed class PlannedFileRecord
    {
        public string path;
        public string originalHash;
        public string newHash;
        public bool hasUtf8Bom;
        public bool endsWithLineTerminator;
        public int lf;
        public int crLf;
        public int cr;
        public List<PlannedEditRecord> edits = new List<PlannedEditRecord>();
    }

    /// <summary>
    /// What one Analyze run found and planned. Public fields, so JsonUtility writes it; the plan itself, with the file bytes, is
    /// a property and stays out of the JSON.
    /// </summary>
    [Serializable]
    internal sealed class AnalysisResult
    {
        public const int CurrentSchema = 1;

        public int schema = CurrentSchema;
        public string project = string.Empty;
        public string unity = string.Empty;
        public string packageVersion = string.Empty;
        public string packageSource = string.Empty;
        public string branch = string.Empty;
        public bool detachedHead;
        public string head = string.Empty;
        public string porcelainHash = string.Empty;
        public bool workingTreeDirty;
        public bool odinAssembliesLoaded;
        public bool odinInspectorDefined;
        public List<string> odinDocs = new List<string>();
        public int rewriteMapVersion;
        public string planHash = string.Empty;
        public int filesScanned;
        public int thirdPartyFiles;
        public int odinInstallFilesSkipped;
        public List<string> odinInstallRoots = new List<string>();
        public int filesPlanned;
        public int editsPlanned;
        public int odinAttributeApplications;
        public int quetzAttributeApplications;
        public int uncheckedArguments;
        public int errors;
        public int warnings;
        public int infos;
        public long durationMilliseconds;
        public string generatedUtc = string.Empty;
        public List<MigrationFinding> findings = new List<MigrationFinding>();
        public List<AttributeApplicationCount> attributeCounts = new List<AttributeApplicationCount>();
        public List<RuleCount> editsPerRule = new List<RuleCount>();
        public List<PlannedFileRecord> plannedFiles = new List<PlannedFileRecord>();
        public List<BuildTargetDefines> defines = new List<BuildTargetDefines>();

        /// <summary>The files the code transfer would write; not serialized.</summary>
        public CodeTransferPlan Plan { get; internal set; } = CodeTransferPlan.Empty;

        public bool Passed => errors == 0;

        /// <summary>The record state.json keeps of this run.</summary>
        public AnalyzeRecord ToRecord(string reportPath)
        {
            return new AnalyzeRecord
            {
                status = Passed ? AnalyzeStatuses.Passed : AnalyzeStatuses.Failed,
                project = project,
                branch = branch,
                head = head,
                porcelainHash = porcelainHash,
                planHash = planHash,
                filesScanned = filesScanned,
                filesPlanned = filesPlanned,
                editsPlanned = editsPlanned,
                errors = errors,
                warnings = warnings,
                infos = infos,
                reportPath = reportPath ?? string.Empty,
                utc = generatedUtc
            };
        }
    }
}