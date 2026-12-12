using System;
using System.Collections.Generic;
using PD.QuetzInspector.Editor.Resolvers;
using PD.QuetzInspector.Editor.State;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>
    /// One pass over one target, frame by frame in <see cref="GoldenMasterHost"/>: a fresh tree with an expansion overlay, drawn until
    /// its layout signature holds on two frames. The forced pass opens every drawn node with children after each frame. The dump job
    /// and InspectAll both drive it.
    /// </summary>
    internal sealed class QuetzDrawPass
    {
        public const int MinFrames = 2;
        public const int MaxDefaultFrames = 6;
        public const int MaxExpandedFrames = 24;

        private readonly Object[] objects;
        private readonly bool expandAll;
        private readonly List<QuetzProperty> opened = new List<QuetzProperty>();
        private SerializedObject serializedObject;

        /// <summary>
        /// The zero-based page every paged list of a new pass shows (ListUiState.DefaultPage, clamped by each list): 0, or a later page for a
        /// golden-master dump of later pages (Decisions.md, K34). Set by the dumper's command line for that dump only.
        /// </summary>
        public static int ListPage { get; set; }

        public QuetzDrawPass(Object[] objects, bool expandAll)
        {
            this.objects = objects;
            this.expandAll = expandAll;
            MaxFrames = expandAll ? MaxExpandedFrames : MaxDefaultFrames;
        }

        public QuetzPropertyTree Tree { get; private set; }

        public ExpansionOverlay Overlay { get; private set; }

        public int MaxFrames { get; }

        public bool Settled { get; private set; }

        public Exception Error { get; private set; }

        public bool TimedOut { get; private set; }

        /// <summary>A failure while reading the tree between frames.</summary>
        public string Failure { get; private set; }

        public string PassName => expandAll ? "expanded" : "default";

        public IEnumerable<GoldenMasterFrame> Run()
        {
            serializedObject = new SerializedObject(objects);
            Overlay = new ExpansionOverlay();
            Tree = new QuetzPropertyTree(serializedObject, Overlay);
            Tree.ListUi.DefaultPage = ListPage;
            QuetzPropertyTree tree = Tree;
            GoldenMasterFrame frame = new GoldenMasterFrame { Draw = () => tree.Draw() };
            long previousSignature = 0;
            for (int i = 0; i < MaxFrames && !Settled; i++)
            {
                yield return frame;
                if (frame.Error != null || frame.TimedOut || GoldenMasterHost.IsCancelRequested)
                {
                    break;
                }

                bool lastFrame = i + 1 >= MaxFrames;
                if (!AfterFrame(expandAll && !lastFrame, ref previousSignature, i + 1 >= MinFrames))
                {
                    break;
                }
            }

            Error = frame.Error;
            TimedOut = frame.TimedOut;
        }

        /// <summary>Closes what the forced pass opened and releases the tree and its SerializedObject.</summary>
        public void Release()
        {
            QuetzPropertyRecorder.CloseOpened(Overlay, opened);
            Tree?.Dispose();
            serializedObject?.Dispose();
            Tree = null;
            serializedObject = null;
        }

        private bool AfterFrame(bool expand, ref long previousSignature, bool canSettle)
        {
            try
            {
                bool expanded = expand && QuetzPropertyRecorder.ExpandDrawn(Tree, Overlay, opened);
                long signature = QuetzPropertyRecorder.Signature(Tree);
                Settled = canSettle && !expanded && signature == previousSignature;
                previousSignature = signature;
                return true;
            }
            catch (Exception exception) when (!InvokeGuard.IsExitGui(exception))
            {
                // Building children reads project types and Unity's drawer registry; a failure ends this pass, not the dump.
                Failure = InvokeGuard.Describe(exception);
                return false;
            }
        }
    }
}