using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace PD.QuetzInspector.Editor.Diagnostics
{
    /// <summary>Streams dump records as gzip-compressed JSON Lines, so a large project never sits in memory as one string.</summary>
    internal sealed class GoldenMasterWriter : IDisposable
    {
        private readonly FileStream file;
        private readonly GZipStream zip;
        private readonly StreamWriter writer;

        private GoldenMasterWriter(string path)
        {
            Path = path;
            file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            zip = new GZipStream(file, System.IO.Compression.CompressionLevel.Optimal);
            writer = new StreamWriter(zip, new UTF8Encoding(false)) { NewLine = "\n" };
        }

        public string Path { get; }

        /// <summary>Opens a writer, or returns null and logs why the file cannot be created.</summary>
        public static GoldenMasterWriter Open(string path)
        {
            try
            {
                string fullPath = System.IO.Path.GetFullPath(path);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath) ?? ".");
                return new GoldenMasterWriter(fullPath);
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is ArgumentException ||
                exception is NotSupportedException)
            {
                Debug.LogError($"[Quetz] Cannot create the golden-master file '{path}': {exception.Message}");
                return null;
            }
        }

        public void Write(object record)
        {
            writer.WriteLine(JsonUtility.ToJson(record));
        }

        public void Dispose()
        {
            try
            {
                writer.Dispose();
            }
            finally
            {
                try
                {
                    zip.Dispose();
                }
                finally
                {
                    file.Dispose();
                }
            }
        }
    }
}