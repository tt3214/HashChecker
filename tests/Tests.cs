using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HashChecker.Core;

namespace HashChecker.Tests
{
    internal static class Program
    {
        private static int _passed;
        private static readonly List<string> Failures = new List<string>();
        private const string Sha256Abc = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

        private static int Main(string[] args)
        {
            var dir = Path.Combine(Path.GetTempPath(), "WUH-HashChecker-Tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                Tests(dir, args);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {Failures.Count} failed");
            foreach (var f in Failures) Console.WriteLine("  FAIL " + f);
            return Failures.Count == 0 ? 0 : 1;
        }

        private static void Tests(string dir, string[] args)
        {
            string Write(string name, byte[] content) { var p = Path.Combine(dir, name); File.WriteAllBytes(p, content); return p; }
            var abc = Write("abc.txt", Encoding.ASCII.GetBytes("abc"));

            // Known test vectors (FIPS 180 / RFC 1321) for "abc".
            Run("SHA-256 of 'abc'", () => Assert(Checksum.ComputeFile(abc, Algorithm.Sha256, null, CancellationToken.None) == Sha256Abc));
            Run("SHA-1 of 'abc'", () => Assert(Checksum.ComputeFile(abc, Algorithm.Sha1, null, CancellationToken.None) == "a9993e364706816aba3e25717850c26c9cd0d89d"));
            Run("MD5 of 'abc'", () => Assert(Checksum.ComputeFile(abc, Algorithm.Md5, null, CancellationToken.None) == "900150983cd24fb0d6963f7d28e17f72"));
            Run("SHA-512 of 'abc'", () => Assert(Checksum.ComputeFile(abc, Algorithm.Sha512, null, CancellationToken.None) ==
                "ddaf35a193617abacc417349ae20413112e6fa4e89a97ea20a9eeee64b55d39a2192992a274fc1a836ba3c23a3feebbd454d4423643ce80e2a9ac94fa54ca49f"));
            Run("SHA-256 of an empty file", () => Assert(Checksum.ComputeFile(Write("empty", new byte[0]), Algorithm.Sha256, null, CancellationToken.None) ==
                "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"));
            Run("Multi-block file (5.5 MB) matches a one-shot hash, progress ends at 1", () =>
            {
                var data = new byte[5 * 1024 * 1024 + 512 * 1024];
                new Random(42).NextBytes(data);
                var p = Write("big.bin", data);
                double last = -1;
                var reports = new List<double>();
                var hex = Checksum.ComputeFile(p, Algorithm.Sha256, new SyncProgress(v => { reports.Add(v); last = v; }), CancellationToken.None);
                using (var sha = SHA256.Create()) Assert(hex == Checksum.ToHex(sha.ComputeHash(data)));
                Assert(last == 1 && reports.All(r => r >= 0 && r <= 1));
            });
            Run("Cancellation stops hashing", () =>
            {
                var p = Write("cancel.bin", new byte[3 * 1024 * 1024]);
                var cts = new CancellationTokenSource();
                cts.Cancel();
                Throws<OperationCanceledException>(() => Checksum.ComputeFile(p, Algorithm.Sha256, null, cts.Token));
            });
            Run("A file open for writing by another program can still be read", () =>
            {
                var p = Write("inuse.txt", Encoding.ASCII.GetBytes("abc"));
                using (new FileStream(p, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                    Assert(Checksum.ComputeFile(p, Algorithm.Sha256, null, CancellationToken.None) == Sha256Abc);
            });

            Run("Parse: bare hash, any case", () =>
            {
                var r = Checksum.Parse("  " + Sha256Abc.ToUpperInvariant() + "  ");
                Assert(r.Hex == Sha256Abc && r.Algorithm == Algorithm.Sha256);
            });
            Run("Parse: sha256sum / SHA256.txt line", () => Assert(Checksum.Parse(Sha256Abc + "  WiFiConnect.exe").Hex == Sha256Abc));
            Run("Parse: 'SHA256: hash'", () => Assert(Checksum.Parse("SHA256: " + Sha256Abc).Hex == Sha256Abc));
            Run("Parse: PowerShell Get-FileHash output", () =>
            {
                var ps = "\r\nAlgorithm       Hash                                                                   Path\r\n---------       ----                                                                   ----\r\nSHA256          " +
                         Sha256Abc.ToUpperInvariant() + "       C:\\Downloads\\abc.txt\r\n";
                Assert(Checksum.Parse(ps).Hex == Sha256Abc);
            });
            Run("Parse: hash written in groups with spaces or colons", () =>
            {
                var spaced = string.Join(" ", Enumerable.Range(0, 32).Select(i => Sha256Abc.Substring(i * 2, 2)));
                Assert(Checksum.Parse(spaced).Hex == Sha256Abc);
                Assert(Checksum.Parse(spaced.Replace(' ', ':')).Hex == Sha256Abc);
            });
            Run("Parse: algorithm from length (32/40/64/128)", () =>
            {
                Assert(Checksum.Parse(new string('a', 32)).Algorithm == Algorithm.Md5);
                Assert(Checksum.Parse(new string('a', 40)).Algorithm == Algorithm.Sha1);
                Assert(Checksum.Parse(new string('a', 128)).Algorithm == Algorithm.Sha512);
            });
            Run("Parse: list of files picks the line naming the file", () =>
            {
                var list = new string('1', 64) + "  other.exe\n" + Sha256Abc + "  abc.txt\n";
                Assert(Checksum.Parse(list, "abc.txt").Hex == Sha256Abc);
                Assert(Checksum.Parse(list, "ABC.TXT").Hex == Sha256Abc);
            });
            Run("Parse: prefers the selected algorithm when several types are listed", () =>
            {
                var both = "MD5: " + new string('b', 32) + "\nSHA256: " + Sha256Abc;
                Assert(Checksum.Parse(both, null, Algorithm.Sha256).Hex == Sha256Abc);
            });
            Run("Parse: rejects text without a usable hash", () =>
            {
                Assert(Checksum.Parse("") == null && Checksum.Parse("hello world") == null);
                Assert(Checksum.Parse(new string('a', 63)) == null && Checksum.Parse(new string('a', 65)) == null);
                Assert(Checksum.Parse(new string('g', 64)) == null && Checksum.Parse(new string('a', 200_000)) == null);
            });

            Run("Compare: match ignores case and surrounding text", () =>
                Assert(Checksum.Compare(Sha256Abc, "SHA256: " + Sha256Abc.ToUpperInvariant()) == CompareResult.Match));
            Run("Compare: one character different -> Mismatch", () =>
                Assert(Checksum.Compare(Sha256Abc, "ca" + Sha256Abc.Substring(2)) == CompareResult.Mismatch));
            Run("Compare: empty -> NoExpected; truncated -> Invalid; other length -> Invalid", () =>
            {
                Assert(Checksum.Compare(Sha256Abc, "  ") == CompareResult.NoExpected);
                Assert(Checksum.Compare(Sha256Abc, Sha256Abc.Substring(0, 60)) == CompareResult.Invalid);
                Assert(Checksum.Compare(Sha256Abc, new string('a', 40)) == CompareResult.Invalid);
            });

            Run("Sidecar: SHA256.txt naming the file is found", () =>
            {
                var sub = Directory.CreateDirectory(Path.Combine(dir, "s1")).FullName;
                File.WriteAllText(Path.Combine(sub, "app.exe"), "abc");
                File.WriteAllText(Path.Combine(sub, "SHA256.txt"), Sha256Abc + "  app.exe\n");
                var s = Checksum.FindSidecar(Path.Combine(sub, "app.exe"));
                Assert(s != null && s.Value.Source == "SHA256.txt" && Checksum.Parse(s.Value.Text, "app.exe").Hex == Sha256Abc);
            });
            Run("Sidecar: <file>.sha256 with only a hash is found", () =>
            {
                var sub = Directory.CreateDirectory(Path.Combine(dir, "s2")).FullName;
                File.WriteAllText(Path.Combine(sub, "tool.zip"), "abc");
                File.WriteAllText(Path.Combine(sub, "tool.zip.sha256"), Sha256Abc);
                Assert(Checksum.FindSidecar(Path.Combine(sub, "tool.zip"))?.Source == "tool.zip.sha256");
            });
            Run("Sidecar: a list for other files is ignored", () =>
            {
                var sub = Directory.CreateDirectory(Path.Combine(dir, "s3")).FullName;
                File.WriteAllText(Path.Combine(sub, "mine.exe"), "abc");
                File.WriteAllText(Path.Combine(sub, "SHA256SUMS"), new string('1', 64) + "  a.exe\n" + new string('2', 64) + "  b.exe\n");
                Assert(Checksum.FindSidecar(Path.Combine(sub, "mine.exe")) == null);
            });
            Run("Sidecar: none present", () => Assert(Checksum.FindSidecar(abc) == null));
            Run("Algorithm names and weakness", () =>
            {
                Assert(Algorithms.Name(Algorithm.Sha256) == "SHA-256" && !Algorithms.IsWeak(Algorithm.Sha512));
                Assert(Algorithms.IsWeak(Algorithm.Md5) && Algorithms.IsWeak(Algorithm.Sha1));
            });
            Run("Size formatting", () =>
                Assert(Checksum.FormatSize(512) == "512 bytes" && Checksum.FormatSize(111104) == "109 KB" && Checksum.FormatSize(1536) == "1.5 KB" && Checksum.FormatSize(5L << 30) == "5 GB"));

            if (args.Contains("--live"))
            {
                Run("LIVE: every published release matches its SHA256.txt", () =>
                {
                    var releases = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\..\..\..\releases"));
                    var checkedCount = 0;
                    foreach (var sums in Directory.GetFiles(releases, "SHA256.txt", SearchOption.AllDirectories))
                    {
                        var parsed = Checksum.Parse(File.ReadAllText(sums));
                        var exe = Directory.GetFiles(Path.GetDirectoryName(sums), "*.exe").Single();
                        Assert(Checksum.FindSidecar(exe)?.Source == "SHA256.txt", exe);
                        Assert(Checksum.ComputeFile(exe, Algorithm.Sha256, null, CancellationToken.None) == parsed.Hex, exe);
                        checkedCount++;
                    }
                    Console.WriteLine("    release files checked: " + checkedCount);
                    Assert(checkedCount >= 5);
                });
            }
        }

        private sealed class SyncProgress : IProgress<double>
        {
            private readonly Action<double> _a;
            public SyncProgress(Action<double> a) { _a = a; }
            public void Report(double value) => _a(value);
        }

        private static void Run(string name, Action test)
        {
            try { test(); _passed++; Console.WriteLine("  ok   " + name); }
            catch (Exception ex) { Failures.Add(name + ": " + ex.Message); Console.WriteLine("  FAIL " + name + ": " + ex.Message); }
        }

        private static void Assert(bool condition, string detail = "") { if (!condition) throw new Exception("assertion failed " + detail); }

        private static void Throws<T>(Action a) where T : Exception
        {
            try { a(); }
            catch (T) { return; }
            throw new Exception("expected " + typeof(T).Name);
        }
    }
}
