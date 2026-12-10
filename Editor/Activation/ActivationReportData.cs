using System;
using System.Collections.Generic;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Activation
{
    /// <summary>One scan of the project for the activation report: the listed types in full-name order, and their counts.</summary>
    internal sealed class ActivationReport
    {
        public readonly List<ActivationReportType> Types = new List<ActivationReportType>();
        public DateTime ScannedAt;
        public double Seconds;
        public bool OdinInstalled;
        public bool FallbackDisabled;
        public int Activated;
        public int Drawn;
        public int TypesWithInert;
        public int TypesWithDepartures;
        public int InertMembers;
        public int DepartureMembers;
        public int Unreadable;
    }

    /// <summary>Who draws a type's inspector, as far as the editor Unity picks tells.</summary>
    internal enum ActivationEditorKind
    {
        QuetzFallback,
        ProjectQuetzEditor,
        UnityDefault,
        CustomEditor,
        Unknown
    }

    /// <summary>One MonoBehaviour or ScriptableObject type of the report.</summary>
    internal sealed class ActivationReportType
    {
        public readonly List<ActivationReportMember> Members = new List<ActivationReportMember>();
        public Type Type;
        public string Name;
        public string Kind;
        public bool IsProjectCode;
        public bool Activated;

        /// <summary>Why the type is activated, or why it is not.</summary>
        public string Reason;

        public ActivationEditorKind EditorKind;
        public string Editor;
        public bool Drawn;

        /// <summary>Null when Quetz draws the type.</summary>
        public string NotDrawnReason;

        public MonoScript Script;
        public string ScriptPath;

        /// <summary>Set when reflection over the type failed; the other fields may then be partial.</summary>
        public string Error;

        public int InertCount;
        public int DepartureCount;
        public string SearchText;
    }

    /// <summary>A member, or a class, that carries Quetz attributes or falls under a departure from Odin.</summary>
    internal sealed class ActivationReportMember
    {
        public readonly List<ActivationDepartureHit> Hits = new List<ActivationDepartureHit>();

        /// <summary>The member path from the host type: "field", "outer.inner", "list[].inner", or "(class) Name".</summary>
        public string Path;

        public string Attributes;

        /// <summary>Null when Quetz draws the member.</summary>
        public string InertReason;

        /// <summary>"D1, D5": the departure ids in the order of Decisions.md.</summary>
        public string DepartureIds;

        /// <summary>"D1, D5: MinValue; D12: inside a list element".</summary>
        public string DepartureText;

        public string SearchText;

        public bool IsInert => InertReason != null;

        public bool HasDepartures => Hits.Count > 0;
    }

    /// <summary>One departure a member falls under, and what on the member selects it.</summary>
    internal struct ActivationDepartureHit
    {
        public string Id;
        public string Trigger;

        public ActivationDepartureHit(string id, string trigger)
        {
            Id = id;
            Trigger = trigger;
        }
    }
}