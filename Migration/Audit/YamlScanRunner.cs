using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// Scans project files in parallel batches, one YamlScanner per worker thread reused across batches. Between batches it reports
    /// progress on the calling thread, which may cancel; nothing here touches the editor. The scanners wait in a locked stack, not a
    /// ConcurrentBag: in the editor's Mono, taking from an empty bag whose items were added on pool threads crashes the editor.
    /// </summary>
    internal static class YamlScanRunner
    {
        private const int MaxBatchFiles = 512;
        private const long MaxBatchWeight = 128L << 20;
        private const long ProbeWeight = 4096L;

        private static readonly string[] LikelyYamlExtensions =
        {
            ".unity", ".prefab", ".asset", ".mat", ".controller", ".overrideController", ".anim", ".mask", ".mixer", ".playable", ".signal", ".lighting",
            ".physicMaterial", ".physicsMaterial2D", ".spriteatlas", ".terrainlayer", ".renderTexture", ".cubemap", ".flare", ".guiskin", ".fontsettings",
            ".brush", ".preset", ".shadervariants", ".giparams"
        };

        /// <summary>
        /// One result per file, in the order of <paramref name="files"/>; null when <paramref name="progress"/> returned false. The
        /// progress callback gets the fraction done and the last file of the batch.
        /// </summary>
        public static YamlFileResult[] Run(string projectRoot, IReadOnlyList<AuditFile> files, bool hashFiles, Func<float, string, bool> progress)
        {
            YamlFileResult[] results = new YamlFileResult[files.Count];
            long total = 0L;
            foreach (AuditFile file in files)
            {
                total += Weight(file);
            }

            Stack<YamlScanner> pool = new Stack<YamlScanner>();
            ParallelOptions options = AuditAssetIndex.ParallelismOptions();
            long done = 0L;
            int next = 0;
            try
            {
                while (next < files.Count)
                {
                    int from = next;
                    long weight = 0L;
                    while (next < files.Count && next - from < MaxBatchFiles && weight < MaxBatchWeight)
                    {
                        weight += Weight(files[next]);
                        next++;
                    }

                    Parallel.For(from, next, options, () => Take(pool, hashFiles), (i, state, scanner) =>
                    {
                        string path = files[i].Path;
                        results[i] = scanner.Scan(MigrationPaths.ToAbsolute(projectRoot, path), path, KeepsAnchors(path));
                        return scanner;
                    }, scanner => Return(pool, scanner));

                    done += weight;
                    if (progress != null && !progress(total > 0L ? (float)done / total : 1f, files[next - 1].Path))
                    {
                        return null;
                    }
                }
            }
            finally
            {
                foreach (YamlScanner scanner in pool)
                {
                    scanner.Dispose();
                }
            }

            return results;
        }

        private static YamlScanner Take(Stack<YamlScanner> pool, bool hashFiles)
        {
            lock (pool)
            {
                return pool.Count > 0 ? pool.Pop() : new YamlScanner(hashFiles);
            }
        }

        private static void Return(Stack<YamlScanner> pool, YamlScanner scanner)
        {
            lock (pool)
            {
                pool.Push(scanner);
            }
        }

        /// <summary>Scenes are referenced only as a whole, so their anchors are dropped once their own local references are checked.</summary>
        public static bool KeepsAnchors(string path)
        {
            return !path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase);
        }

        // A file that is probably not YAML costs one small read; a likely one costs its size.
        private static long Weight(AuditFile file)
        {
            foreach (string extension in LikelyYamlExtensions)
            {
                if (file.Path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                {
                    return Math.Max(file.Length, ProbeWeight);
                }
            }

            return file.Path.StartsWith(AuditProjectFiles.SettingsRoot + "/", StringComparison.Ordinal) ? Math.Max(file.Length, ProbeWeight) : ProbeWeight;
        }
    }
}