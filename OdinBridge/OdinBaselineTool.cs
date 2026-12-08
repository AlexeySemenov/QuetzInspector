using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Activation;
using PD.QuetzInspector.Editor.Diagnostics;
using PD.QuetzInspector.Editor.Utilities;
using Sirenix.OdinInspector.Editor;
using UnityEditor;

namespace PD.QuetzInspector.OdinBridge
{
    /// <summary>
    /// Odin's side of the baseline. It reuses the golden master's settings, type walk and forced expansion, so a baseline and a
    /// dump of the same commit see the same objects in the same states.
    /// </summary>
    internal sealed class OdinBaselineTool : BaselineTool
    {
        private static readonly string defaultEditor = TypeNames.Format(typeof(OdinEditor));

        public override string Name => "odin";

        public override string Version => OdinFeatures.Version;

        public override InspectorFeatureScanner CreateScanner()
        {
            return OdinFeatures.CreateScanner();
        }

        public override bool IsExcluded(Type type)
        {
            return OdinFeatures.IsExcluded(type);
        }

        public override IDisposable ApplySettings(List<GoldenMasterSetting> described)
        {
            OdinDumpSettings settings = OdinDumpSettings.Apply();
            described.AddRange(settings.Describe());
            return new Restorer(settings);
        }

        public override bool IsDefaultEditor(string editorType)
        {
            return editorType == defaultEditor;
        }

        public override BaselineTree CreateTree(SerializedObject serializedObject)
        {
            PropertyTree tree = PropertyTree.Create(serializedObject);
            tree.DrawMonoScriptObjectField = GeneralDrawerConfig.Instance.ShowMonoScriptInEditor;
            tree.UpdateTree();
            return new OdinBaselineTree(tree);
        }

        private sealed class Restorer : IDisposable
        {
            private readonly OdinDumpSettings settings;

            public Restorer(OdinDumpSettings settings)
            {
                this.settings = settings;
            }

            public void Dispose()
            {
                settings.Restore();
            }
        }

        private sealed class OdinBaselineTree : BaselineTree
        {
            private readonly PropertyTree tree;
            private readonly List<InspectorProperty> opened = new List<InspectorProperty>();

            public OdinBaselineTree(PropertyTree tree)
            {
                this.tree = tree;
            }

            public override void Draw()
            {
                tree.Draw(false);
            }

            public override bool ExpandDrawn()
            {
                return OdinPropertyRecorder.ExpandDrawn(tree, opened);
            }

            public override long Signature()
            {
                return OdinPropertyRecorder.Signature(tree);
            }

            public override void Dispose()
            {
                try
                {
                    OdinPropertyRecorder.CloseOpened(opened);
                }
                finally
                {
                    (tree as IDisposable)?.Dispose();
                }
            }
        }
    }
}