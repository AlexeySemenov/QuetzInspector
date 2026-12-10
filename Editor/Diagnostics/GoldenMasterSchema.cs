using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    // The golden-master dump is JSON Lines inside gzip: one header line, one line per entry, one line per census type and a
    // footer. Odin's dumper and Quetz's write the same records, so a dump taken before migration can be diffed against one
    // taken after it. Documentation~/GoldenMaster.md describes every field.

    [Serializable]
    internal sealed class GoldenMasterHeader
    {
        public const int CurrentSchema = 1;

        public string record = "header";
        public int schema = CurrentSchema;
        public string tool;
        public string toolVersion;
        public string project;
        public string branch;
        public string commit;
        public bool workingTreeDirty;
        public string unity;
        public float inspectorWidth;
        public string scope;
        public int dirtyLoadedScenes;
        public List<GoldenMasterSetting> settings = new List<GoldenMasterSetting>();
        public string generatedUtc;
    }

    /// <summary>A setting of the drawing framework that shapes the dump, such as a per-user list default.</summary>
    [Serializable]
    internal sealed class GoldenMasterSetting
    {
        public string name;
        public string value;
    }

    [Serializable]
    internal sealed class GoldenMasterEntry
    {
        public string record = "entry";
        public string key;
        public string kind;
        public string type;
        public int targetCount;
        public string editorType;
        public bool dirtied;
        public bool wasDirty;
        public string error;
        public List<string> notes = new List<string>();
        public List<GoldenMasterProperty> properties = new List<GoldenMasterProperty>();
        public List<GoldenMasterProperty> expanded = new List<GoldenMasterProperty>();
        public List<GoldenMasterContextMenu> contextMenus = new List<GoldenMasterContextMenu>();
    }

    [Serializable]
    internal sealed class GoldenMasterProperty
    {
        public string path;
        public string unityPath;
        public string kind;
        public string label;
        public bool labelHidden;
        public string labelSource;
        public bool visible;
        public bool enabled;
        public bool expanded;
        public int depth;
        public int siblingIndex;
        public string groupKind;
        public string groupId;
        public string valueType;
        public string managedType;
        public string valueState;
        public string[] targetManagedTypes;
        public int[] targetCounts;
        public string[] attributes;
        public string value;
        public float x;
        public float y;
        public float width;
        public float height;
        public bool prefabOverride;
        public int listCount = -1;
        public bool listPaging;
        public int listPageSize;
        public bool listDraggable;
        public bool listAddVisible;
        public bool listRemoveVisible;
        public bool listFoldout;
        public string listElementLabel;

        /// <summary>GUI.enabled while the property drew (Quetz only; the Odin bridge leaves it false).</summary>
        public bool guiEnabled;

        /// <summary>
        /// The node's messages in drawn order as "kind|Severity|text", kind info, validation or fault (Quetz only; the Odin bridge writes an
        /// empty array). The compare ignores it; the message oracle checks it.
        /// </summary>
        public string[] messages;
    }

    [Serializable]
    internal sealed class GoldenMasterContextMenu
    {
        public string role;
        public string path;
        public string[] items;
    }

    [Serializable]
    internal sealed class GoldenMasterCensusRecord
    {
        public string record = "census";
        public string type;
        public string editorType;
        public int instances;
        public int files;
        public bool nonObjectCollections;
        public bool nestedInitializers;
    }

    [Serializable]
    internal sealed class GoldenMasterFooter
    {
        public string record = "footer";
        public int entries;
        public int census;
        public int errors;
        public int dirtied;
        public int wasDirty;
        public int unsettled;
        public bool cancelled;
    }

    internal static class GoldenMasterKinds
    {
        public const string Asset = "asset";
        public const string SubAsset = "subasset";
        public const string PrefabComponent = "prefabComponent";
        public const string SceneComponent = "sceneComponent";
        public const string Pair = "pair";
        public const string TypeDefault = "typeDefault";

        public const string Value = "value";
        public const string Method = "method";
        public const string Group = "group";
        public const string List = "list";
        public const string ManagedReference = "managedRef";
        public const string InlineEditor = "inlineEditor";

        public const string MenuListHeader = "listHeader";
        public const string MenuListRow = "listRow";
        public const string MenuComposite = "composite";

        public const string LabelDrawn = "drawn";
        public const string LabelCached = "cached";
        public const string LabelDerived = "derived";
    }
}