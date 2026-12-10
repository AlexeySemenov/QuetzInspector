using System;
using System.IO;
using System.Security.Cryptography;

namespace PD.QuetzInspector.Migration.Audit
{
    /// <summary>
    /// Streams the lines of a file through one reusable buffer, hashing the bytes as they are read, so a scan allocates nothing per
    /// line and holds at most one buffer of any file. A line longer than the buffer is returned truncated to its start and the rest
    /// is skipped; Unity writes long lines only for hex data, which holds no references.
    /// </summary>
    internal sealed class YamlLineReader
    {
        public const int Capacity = 1 << 20;

        private readonly byte[] buffer = new byte[Capacity];
        private Stream stream;
        private HashAlgorithm hash;
        private int start;
        private int end;
        private bool endOfStream;
        private bool skipping;

        public byte[] Buffer => buffer;

        public long Length { get; private set; }

        /// <summary>Starts a file whose first <paramref name="prefixLength"/> bytes were already read into <paramref name="prefix"/>.</summary>
        public void Open(Stream source, HashAlgorithm sha, byte[] prefix, int prefixLength)
        {
            stream = source;
            hash = sha;
            hash?.Initialize();
            start = 0;
            end = 0;
            endOfStream = false;
            skipping = false;
            Length = 0L;
            System.Buffer.BlockCopy(prefix, 0, buffer, 0, prefixLength);
            Consume(0, prefixLength);
        }

        /// <summary>The next line without its terminator; false at the end of the file.</summary>
        public bool ReadLine(out int lineStart, out int lineLength, out bool truncated)
        {
            while (true)
            {
                int newline = AuditBytes.IndexOf(buffer, (byte)'\n', start, end);
                if (newline >= 0)
                {
                    if (skipping)
                    {
                        skipping = false;
                        start = newline + 1;
                        continue;
                    }

                    lineStart = start;
                    lineLength = newline - start;
                    if (lineLength > 0 && buffer[newline - 1] == (byte)'\r')
                    {
                        lineLength--;
                    }

                    start = newline + 1;
                    truncated = false;
                    return true;
                }

                if (endOfStream)
                {
                    bool hasRest = !skipping && start < end;
                    lineStart = start;
                    lineLength = end - start;
                    if (hasRest && buffer[end - 1] == (byte)'\r')
                    {
                        lineLength--;
                    }

                    start = end;
                    skipping = false;
                    truncated = false;
                    return hasRest;
                }

                if (skipping)
                {
                    start = 0;
                    end = 0;
                }
                else if (start > 0)
                {
                    System.Buffer.BlockCopy(buffer, start, buffer, 0, end - start);
                    end -= start;
                    start = 0;
                }
                else if (end == buffer.Length)
                {
                    lineStart = 0;
                    lineLength = end;
                    start = end;
                    skipping = true;
                    truncated = true;
                    return true;
                }

                Fill();
            }
        }

        /// <summary>Reads what is left of the file into the hash and returns the SHA-256 as hex; empty without a hash.</summary>
        public string Finish()
        {
            while (!endOfStream)
            {
                start = 0;
                end = 0;
                Fill();
            }

            if (hash == null)
            {
                return string.Empty;
            }

            hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return AuditBytes.Hex(hash.Hash);
        }

        private void Fill()
        {
            int count = stream.Read(buffer, end, buffer.Length - end);
            if (count <= 0)
            {
                endOfStream = true;
                return;
            }

            Consume(end, count);
        }

        private void Consume(int offset, int count)
        {
            if (hash != null)
            {
                int start = offset;
                int stop = offset + count;
                for (int i = offset; i < stop; i++)
                {
                    if (buffer[i] == (byte)'\r')
                    {
                        if (i > start)
                        {
                            hash.TransformBlock(buffer, start, i - start, null, 0);
                        }

                        start = i + 1;
                    }
                }

                if (stop > start)
                {
                    hash.TransformBlock(buffer, start, stop - start, null, 0);
                }
            }

            end = offset + count;
            Length += count;
        }
    }
}