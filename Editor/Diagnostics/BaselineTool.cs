using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;
using UnityEditor;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// What a baseline needs from the inspector it measures. Odin implements it in the OdinBridge assembly before migration and
    /// Quetz after it; everything else, the scenarios, the frames and the statistics, is shared so the two runs measure the
    /// same thing.
    /// </summary>
    internal abstract class BaselineTool
    {
        public abstract string Name { get; }

        public abstract string Version { get; }

        /// <summary>The objects the tool draws, by the same walk the golden master uses.</summary>
        public abstract InspectorFeatureScanner CreateScanner();

        /// <summary>The tool's own types, such as its config assets, which are never measured.</summary>
        public abstract bool IsExcluded(Type type);

        /// <summary>
        /// Puts the tool's per-user settings into the state a measurement needs, records them in <paramref name="described"/>,
        /// and returns what puts them back. Disposing it twice is harmless.
        /// </summary>
        public abstract IDisposable ApplySettings(List<GoldenMasterSetting> described);

        /// <summary>True for the editor the tool gives every object without an editor of its own, as named by EditorTypeResolver.</summary>
        public abstract bool IsDefaultEditor(string editorType);

        /// <summary>The tool's property tree for <paramref name="serializedObject"/>, drawn without an editor around it.</summary>
        public abstract BaselineTree CreateTree(SerializedObject serializedObject);
    }

    /// <summary>A property tree drawn directly, which is the only way to open every foldout the same way for both tools.</summary>
    internal abstract class BaselineTree : IDisposable
    {
        /// <summary>Draws the tree in the current GUI pass.</summary>
        public abstract void Draw();

        /// <summary>Opens every drawn property with children that is still closed; true when anything opened.</summary>
        public abstract bool ExpandDrawn();

        /// <summary>A fingerprint of what was drawn and where; equal on two frames means the layout settled.</summary>
        public abstract long Signature();

        /// <summary>Closes what <see cref="ExpandDrawn"/> opened and releases the tree.</summary>
        public abstract void Dispose();
    }
}