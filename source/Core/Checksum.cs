using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HashChecker.Core
{
    public enum Algorithm { Sha256, Sha512, Sha1, Md5 }

    public enum CompareResult { NoExpected, Invalid, Match, Mismatch }

    public static class Algorithms
    {
        public static readonly Algorithm[] All = { Algorithm.Sha256, Algorithm.Sha512, Algorithm.Sha1, Algorithm.Md5 };

        public static string Name(Algorithm a)
        {
            switch (a)
            {
                case Algorithm.Sha512: return "SHA-512";
                case Algorithm.Sha1: return "SHA-1";
                case Algorithm.Md5: return "MD5";
                default: return "SHA-256";
            }
        }

        public static int HexLength(Algorithm a)
        {
            switch (a)
            {
                case Algorithm.Sha512: return 128;
                case Algorithm.Sha1: return 40;
                case Algorithm.Md5: return 32;
                default: return 64;
            }
        }

        /// <summary>MD5 and SHA-1 can be forged: fine for spotting a broken download, not for proving a file is genuine.</summary>
        public static bool IsWeak(Algorithm a) => a == Algorithm.Sha1 || a == Algorithm.Md5;

        public static Algorithm? FromHexLength(int length)
        {
            foreach (var a in All) if (HexLength(a) == length) return a;
            return null;
        }

        public static HashAlgorithm Create(Algorithm a)
        {
            switch (a)
            {
                case Algorithm.Sha512: return SHA512.Create();
                case Algorithm.Sha1: return SHA1.Create();
                case Algorithm.Md5: return MD5.Create();
                default: return SHA256.Create();
            }
        }
    }

    /// <summary>What was found in pasted text.</summary>
    public sealed class ParsedChecksum
    {
        public string Hex { get; set; }
        public Algorithm Algorithm { get; set; }
    }

    public static class Checksum
    {
        private static readonly Regex HexRun = new Regex(@"(?<![0-9A-Fa-f])[0-9A-Fa-f]{32,128}(?![0-9A-Fa-f])", RegexOptions.Compiled);

        /// <summary>
        /// Finds a checksum in pasted text: a bare hash, a "hash  file" line (sha256sum / SHA256.txt),
        /// "SHA256: hash", or PowerShell Get-FileHash output. Spaces or colons inside the hash are allowed.
        /// When several hashes are present, prefers one on a line that mentions <paramref name="fileName"/>,
        /// then one matching <paramref name="preferred"/>. Null when nothing usable is found.
        /// </summary>
        public static ParsedChecksum Parse(string text, string fileName = null, Algorithm? preferred = null)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 100_000) return null;
            var candidates = new List<(string Hex, string Line)>();
            foreach (var rawLine in text.Replace("\r", "").Split('\n'))
            {
                foreach (Match m in HexRun.Matches(rawLine)) candidates.Add((m.Value, rawLine));
                // A single hash written in groups, e.g. "d1 58 60 46 ..." or "D1:58:60:...".
                if (candidates.All(c => c.Line != rawLine))
                {
                    var compact = Regex.Replace(rawLine.Trim(), @"[\s:\-]", "");
                    if (Regex.IsMatch(compact, "^[0-9A-Fa-f]+$")) candidates.Add((compact, rawLine));
                }
            }
            var usable = candidates.Where(c => Algorithms.FromHexLength(c.Hex.Length) != null).ToList();
            if (usable.Count == 0) return null;
            var pick = usable.FirstOrDefault(c => !string.IsNullOrEmpty(fileName) && c.Line.IndexOf(fileName, StringComparison.OrdinalIgnoreCase) >= 0);
            if (pick.Hex == null && preferred != null) pick = usable.FirstOrDefault(c => c.Hex.Length == Algorithms.HexLength(preferred.Value));
            if (pick.Hex == null) pick = usable[0];
            return new ParsedChecksum { Hex = pick.Hex.ToLowerInvariant(), Algorithm = Algorithms.FromHexLength(pick.Hex.Length).Value };
        }

        public static CompareResult Compare(string actualHex, string expectedText)
        {
            if (string.IsNullOrWhiteSpace(expectedText)) return CompareResult.NoExpected;
            var expected = Parse(expectedText);
            if (expected == null || actualHex == null || expected.Hex.Length != actualHex.Length) return CompareResult.Invalid;
            return string.Equals(expected.Hex, actualHex, StringComparison.OrdinalIgnoreCase) ? CompareResult.Match : CompareResult.Mismatch;
        }

        /// <summary>Hashes a file in 1 MB blocks, reporting progress from 0 to 1. Lowercase hex.</summary>
        public static string ComputeFile(string path, Algorithm algorithm, IProgress<double> progress, CancellationToken ct)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan))
            using (var hash = Algorithms.Create(algorithm))
            {
                var buffer = new byte[1 << 20];
                long total = stream.Length, done = 0;
                var lastReport = DateTime.MinValue;
                int read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    ct.ThrowIfCancellationRequested();
                    hash.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    if (progress != null && (DateTime.UtcNow - lastReport).TotalMilliseconds > 100)
                    {
                        progress.Report(total > 0 ? (double)done / total : 1);
                        lastReport = DateTime.UtcNow;
                    }
                }
                hash.TransformFinalBlock(buffer, 0, 0);
                progress?.Report(1);
                return ToHex(hash.Hash);
            }
        }

        public static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

        /// <summary>
        /// Looks next to the file for a published checksum (SHA256.txt, SHA256SUMS, file.sha256 ...)
        /// that mentions the file or contains a single hash. Returns the file's text, or null.
        /// </summary>
        public static (string Text, string Source)? FindSidecar(string filePath)
        {
            var dir = Path.GetDirectoryName(filePath);
            var name = Path.GetFileName(filePath);
            if (dir == null) return null;
            var names = new[]
            {
                name + ".sha256", name + ".sha512", name + ".sha1", name + ".md5",
                "SHA256.txt", "SHA256SUMS", "SHA256SUMS.txt", "sha256sum.txt", "checksums.txt", "CHECKSUMS.txt", "SHA512SUMS",
            };
            foreach (var candidate in names)
            {
                var p = Path.Combine(dir, candidate);
                try
                {
                    if (!File.Exists(p) || new FileInfo(p).Length > 100_000) continue;
                    var text = File.ReadAllText(p);
                    var parsed = Parse(text, name);
                    if (parsed == null) continue;
                    var lines = text.Split('\n').Count(l => HexRun.IsMatch(l));
                    // A list of several files only counts if it names this file.
                    if (lines > 1 && text.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    return (text, candidate);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return null;
        }

        public static string FormatSize(long bytes)
        {
            string[] units = { "bytes", "KB", "MB", "GB", "TB" };
            double v = bytes;
            var i = 0;
            while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
            return i == 0 ? bytes.ToString("N0") + " bytes" : v.ToString(v >= 100 ? "0" : "0.#") + " " + units[i];
        }
    }
}
