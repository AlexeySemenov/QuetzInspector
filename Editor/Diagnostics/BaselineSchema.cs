using System;
using System.Collections.Generic;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    // The performance baseline is one JSON file per run: what the inspector costs to draw, measured the same way for Odin
    // before migration and for Quetz after it, on the same machine. Documentation~/Baseline.md describes every field.

    [Serializable]
    internal sealed class BaselineReport
    {
        public const int CurrentSchema = 1;

        public string record = "baseline";
        public int schema = CurrentSchema;
        public string tool;
        public string toolVersion;
        public string mode;
        public string project;
        public string branch;
        public string commit;
        public bool workingTreeDirty;
        public string unity;
        public float inspectorWidth;
        public string scope;
        public string generatedUtc;
        public BaselineMachine machine = new BaselineMachine();
        public BaselineParameters parameters = new BaselineParameters();
        public List<GoldenMasterSetting> settings = new List<GoldenMasterSetting>();
        public List<BaselineTarget> targets = new List<BaselineTarget>();
        public List<BaselineSweepEntry> sweep = new List<BaselineSweepEntry>();
        public List<BaselineReload> reloads = new List<BaselineReload>();
        public List<BaselineImage> images = new List<BaselineImage>();
        public List<string> notes = new List<string>();
        public bool cancelled;
    }

    /// <summary>What the numbers depend on besides the inspector: they compare only against a run on the same machine and settings.</summary>
    [Serializable]
    internal sealed class BaselineMachine
    {
        public string cpu;
        public int cores;
        public int memoryMb;
        public string gpu;
        public string os;
        public string battery;
        public string codeOptimization;
        public bool debuggerAttached;
        public float pixelsPerPoint;
        public long stopwatchFrequency;
        public string allocationCounter;
    }

    [Serializable]
    internal sealed class BaselineParameters
    {
        public int firstDrawTrials;
        public int warmupFrames;
        public int measuredFrames;
        public int editCycles;
        public int maxExpandFrames;
        public int sweepFrames;
        public int reloads;
    }

    /// <summary>One reference target, measured in every scenario.</summary>
    [Serializable]
    internal sealed class BaselineTarget
    {
        public string key;
        public string kind;
        public string type;
        public string assetPath;
        public string editorType;
        public int targetCount;
        public string editedProperty;
        public string editedExpandedProperty;
        public bool dirtied;
        public string error;
        public List<string> notes = new List<string>();
        public List<BaselineScenario> scenarios = new List<BaselineScenario>();
    }

    /// <summary>
    /// One way of drawing a target. A frame is one Layout and one Repaint; an edit cycle adds a keystroke's Layout and KeyDown
    /// before them and the value change between. Times are milliseconds, allocations bytes on the main thread.
    /// </summary>
    [Serializable]
    internal sealed class BaselineScenario
    {
        public string name;
        public string path;
        public int samples;
        public float contentHeight;
        public BaselineStat createMs = new BaselineStat();
        public BaselineStat layoutMs = new BaselineStat();
        public BaselineStat repaintMs = new BaselineStat();
        public BaselineStat eventMs = new BaselineStat();
        public BaselineStat applyMs = new BaselineStat();
        public BaselineStat frameMs = new BaselineStat();
        public BaselineStat frameBytes = new BaselineStat();
        public BaselineStat frameAllocations = new BaselineStat();
        public string error;
    }

    [Serializable]
    internal sealed class BaselineStat
    {
        public int n;
        public double min;
        public double median;
        public double p90;
        public double max;
        public double mean;
    }

    /// <summary>One target of the project-wide sweep: a first draw in a fresh editor and a few steady frames.</summary>
    [Serializable]
    internal sealed class BaselineSweepEntry
    {
        public string key;
        public string kind;
        public string type;
        public string editorType;
        public bool measured;
        public bool firstOfType;
        public double createMs;
        public double firstMs;
        public double firstBytes;
        public double steadyMs;
        public double steadyBytes;
        public float contentHeight;
        public bool dirtied;
        public string error;
    }

    /// <summary>One domain reload: the time from the request to the first editor update after it, and Unity's own breakdown.</summary>
    [Serializable]
    internal sealed class BaselineReload
    {
        public double measuredMs;
        public double unityTotalMs;
        public List<GoldenMasterSetting> unitySteps = new List<GoldenMasterSetting>();
    }

    /// <summary>One gallery picture: a target drawn whole, in its default state through its editor or forced open through the tree.</summary>
    [Serializable]
    internal sealed class BaselineImage
    {
        public string key;
        public string kind;
        public string type;
        public string assetPath;
        public string editorType;
        public string state;
        public string path;
        public string file;
        public int width;
        public int height;
        public float contentHeight;
        public bool truncated;
        public string error;
    }

    internal static class BaselineScenarioNames
    {
        public const string FirstInDomain = "firstInDomain";
        public const string FirstDraw = "firstDraw";
        public const string Steady = "steady";
        public const string SteadyTree = "steadyTree";
        public const string Expanded = "expanded";
        public const string Edit = "edit";
        public const string EditExpanded = "editExpanded";

        public const string DefaultState = "default";
        public const string ExpandedState = "expanded";

        public const string EditorPath = "editor";
        public const string TreePath = "tree";
    }
}