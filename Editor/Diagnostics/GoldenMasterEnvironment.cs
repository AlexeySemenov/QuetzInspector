using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>The project, git and output facts a dump header carries.</summary>
    internal static class GoldenMasterEnvironment
    {
        public const string OutputFolder = "Library/QuetzInspector/GoldenMaster";
        private const int GitTimeoutMilliseconds = 10000;

        public static string ProjectRoot => Path.GetDirectoryName(Application.dataPath)?.Replace('\\', '/') ?? ".";

        public static string ProjectName => Path.GetFileName(ProjectRoot);

        public static GoldenMasterHeader CreateHeader(string tool, string toolVersion, string scope)
        {
            string status = RunGit("status --porcelain --untracked-files=no");
            return new GoldenMasterHeader
            {
                tool = tool,
                toolVersion = toolVersion,
                project = ProjectName,
                branch = RunGit("rev-parse --abbrev-ref HEAD"),
                commit = RunGit("rev-parse HEAD"),
                workingTreeDirty = !string.IsNullOrEmpty(status),
                unity = Application.unityVersion,
                inspectorWidth = GoldenMasterHost.InspectorWidth,
                scope = scope,
                dirtyLoadedScenes = CountDirtyLoadedScenes(),
                generatedUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
            };
        }

        /// <summary>
        /// Library/QuetzInspector/GoldenMaster/&lt;tool&gt;-&lt;project&gt;-&lt;commit&gt;[-dirty][-suffix][-n].jsonl.gz. An existing dump is
        /// never overwritten: a second dump of the same commit gets the next free number, so a determinism check has two files.
        /// </summary>
        public static string DefaultOutputPath(GoldenMasterHeader header, string suffix)
        {
            return UniqueOutputPath(OutputFolder, OutputStem(header) + suffix, ".jsonl.gz");
        }

        /// <summary>The name every output of a run starts with: &lt;tool&gt;-&lt;project&gt;-&lt;commit&gt;[-dirty].</summary>
        public static string OutputStem(GoldenMasterHeader header)
        {
            string commit = string.IsNullOrEmpty(header.commit) ? "nogit" : header.commit.Substring(0, Math.Min(10, header.commit.Length));
            return $"{header.tool}-{header.project}-{commit}{(header.workingTreeDirty ? "-dirty" : string.Empty)}";
        }

        /// <summary>
        /// &lt;folder&gt;/&lt;stem&gt;&lt;extension&gt; under the project root, or &lt;stem&gt;-&lt;n&gt;&lt;extension&gt; with the next free number when a file
        /// or folder of that name exists: an output is never overwritten.
        /// </summary>
        public static string UniqueOutputPath(string folder, string stem, string extension)
        {
            string root = Path.Combine(ProjectRoot, folder);
            string path = Path.Combine(root, stem + extension);
            for (int number = 2; File.Exists(path) || Directory.Exists(path); number++)
            {
                path = Path.Combine(root, $"{stem}-{number.ToString(CultureInfo.InvariantCulture)}{extension}");
            }

            return path.Replace('\\', '/');
        }

        /// <summary>An explicit output path, taken relative to the project root unless it is absolute.</summary>
        public static string ResolveOutputPath(string path)
        {
            return Path.Combine(ProjectRoot, path).Replace('\\', '/');
        }

        public static string GetCommandLineValue(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int i = 0; i < arguments.Length - 1; i++)
            {
                if (string.Equals(arguments[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return arguments[i + 1];
                }
            }

            return null;
        }

        public static bool HasCommandLineFlag(string name)
        {
            foreach (string argument in Environment.GetCommandLineArgs())
            {
                if (string.Equals(argument, name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static bool CanStartDump()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                Debug.LogError("[Quetz] Leave play mode and wait for compilation and imports before dumping.");
                return false;
            }

            if (GoldenMasterHost.IsRunning)
            {
                Debug.LogError("[Quetz] A golden-master dump or a baseline is already running.");
                return false;
            }

            if (BaselineReloads.IsRunning)
            {
                Debug.LogError("[Quetz] A domain-reload baseline is running; wait for it to finish.");
                return false;
            }

            if (CountDirtyLoadedScenes() > 0)
            {
                Debug.LogError("[Quetz] Save or discard the changes in the open scenes first; a dump must not record unsaved edits.");
                return false;
            }

            return true;
        }

        private static int CountDirtyLoadedScenes()
        {
            int count = 0;
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded && scene.isDirty)
                {
                    count++;
                }
            }

            return count;
        }

        private static string RunGit(string arguments)
        {
            ProcessStartInfo info = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = ProjectRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            try
            {
                using (Process process = Process.Start(info))
                {
                    if (process == null)
                    {
                        return string.Empty;
                    }

                    string output = process.StandardOutput.ReadToEnd();
                    return process.WaitForExit(GitTimeoutMilliseconds) && process.ExitCode == 0 ? output.Trim() : string.Empty;
                }
            }
            catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException)
            {
                // Without git the header simply carries no commit.
                return string.Empty;
            }
        }
    }
}