using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using HakoOnna.Multiplayer;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace HakoOnna.EditorTools
{
    // The release's part of the update at launch (GameUpdater, UpdateManifest; the user, 2026-12-04). RoomServerBuild.
    // BuildRelease calls Prepare on the finished game folder:
    //   1. KaidanUpdater.exe is compiled from Assets/_Game/Updater~ with the .NET Framework's own csc, into the folder;
    //   2. every file is cut into chunks where its content says so (a rolling hash; 256 KB to 4 MB, about 1 MB on
    //      average), so an asset file that changed in places keeps most of its chunks from the last release;
    //   3. each chunk not yet in Builds/Release/_chunks is gzipped there as <sha256>.bin (what the server serves);
    //   4. the manifest goes beside the exe (update_manifest.json, what this release is) and to
    //      Builds/Release/<version>/update/manifest.json (what Deploy~/Ship-Release.ps1 publishes).
    internal static class ReleaseUpdate
    {
        internal const string ChunkStore = "Builds/Release/_chunks";
        private const int MinChunk = 256 * 1024, MaxChunk = 4 * 1024 * 1024;
        private const ulong CutMask = (1UL << 20) - 1;   // about 1 MB between cuts, past the minimum
        private const string UpdaterSource = "Assets/_Game/Updater~/KaidanUpdater.cs";

        private static readonly ulong[] Gear = MakeGear();

        internal static void Prepare(string game, string exeName, string version, string releaseFolder)
        {
            CompileUpdater(Path.Combine(game, GameUpdater.UpdaterExe));
            Directory.CreateDirectory(ChunkStore);
            var manifest = new UpdateManifest { version = version, exe = exeName };
            var files = new List<UpdateFile>();
            int stored = 0;
            long bytes = 0;
            foreach (var full in Directory.GetFiles(game, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
            {
                var relative = full.Substring(game.Length).TrimStart('\\', '/').Replace('\\', '/');
                var top = relative.Split('/')[0];
                if (top.EndsWith("_DoNotShip", StringComparison.Ordinal) || top == "_update" ||
                    relative == UpdateManifest.FileName) continue;
                files.Add(Cut(full, relative, ref stored));
                bytes += files[files.Count - 1].size;
            }
            manifest.files = files.ToArray();
            var json = JsonUtility.ToJson(manifest);
            UpdateManifest.Parse(json);   // what the game will read must read back
            File.WriteAllText(Path.Combine(game, UpdateManifest.FileName), json, new UTF8Encoding(false));
            var update = Path.Combine(releaseFolder, "update");
            Directory.CreateDirectory(update);
            File.WriteAllText(Path.Combine(update, "manifest.json"), json, new UTF8Encoding(false));
            int chunks = files.Sum(f => f.chunks.Length);
            Debug.Log("[Hako Server] Update manifest " + version + ": " + files.Count + " files, " + (bytes >> 20) + " MB, " +
                      chunks + " chunks, " + stored + " of them new in " + Path.GetFullPath(ChunkStore));
        }

        private static UpdateFile Cut(string full, string relative, ref int stored)
        {
            var file = new UpdateFile { path = relative, size = new FileInfo(full).Length };
            var chunks = new List<UpdateChunk>();
            var current = new MemoryStream(MaxChunk);
            using (var whole = SHA256.Create())
            using (var input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            {
                var buffer = new byte[1 << 20];
                ulong hash = 0;
                int got;
                while ((got = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    whole.TransformBlock(buffer, 0, got, null, 0);
                    int start = 0;
                    for (int i = 0; i < got; i++)
                    {
                        hash = (hash << 1) + Gear[buffer[i]];
                        long length = current.Length + (i - start + 1);
                        if (length >= MaxChunk || length >= MinChunk && (hash & CutMask) == 0)
                        {
                            current.Write(buffer, start, i - start + 1);
                            start = i + 1;
                            chunks.Add(Store(current.ToArray(), ref stored));
                            current.SetLength(0);
                            hash = 0;
                        }
                    }
                    current.Write(buffer, start, got - start);
                }
                if (current.Length > 0 || chunks.Count == 0 && file.size > 0) chunks.Add(Store(current.ToArray(), ref stored));
                whole.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                file.sha256 = Hex(whole.Hash);
            }
            file.chunks = chunks.ToArray();
            return file;
        }

        private static UpdateChunk Store(byte[] bytes, ref int stored)
        {
            string hash;
            using (var sha = SHA256.Create()) hash = Hex(sha.ComputeHash(bytes));
            var path = Path.Combine(ChunkStore, hash + ".bin");
            if (!File.Exists(path))
            {
                using (var packed = new MemoryStream())
                {
                    using (var zip = new GZipStream(packed, System.IO.Compression.CompressionLevel.Optimal, true))
                        zip.Write(bytes, 0, bytes.Length);
                    File.WriteAllBytes(path + ".part", packed.ToArray());
                }
                File.Move(path + ".part", path);
                stored++;
            }
            return new UpdateChunk { h = hash, n = bytes.Length, z = (int)new FileInfo(path).Length };
        }

        private static void CompileUpdater(string output)
        {
            var csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
            if (!File.Exists(csc)) throw new FileNotFoundException("The .NET Framework compiler is missing", csc);
            var start = new ProcessStartInfo(csc,
                "-nologo -target:winexe -platform:x64 -optimize+ -r:System.Windows.Forms.dll \"-out:" +
                Path.GetFullPath(output) + "\" \"" + Path.GetFullPath(UpdaterSource) + "\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (var process = Process.Start(start))
            {
                var said = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 || !File.Exists(output))
                    throw new InvalidOperationException("[Hako Server] KaidanUpdater.exe did not compile: " + said);
            }
        }

        // The rolling hash's table: fixed, so the same bytes are cut in the same places in every release.
        private static ulong[] MakeGear()
        {
            var table = new ulong[256];
            ulong state = 0x4B414944414E5550UL;
            for (int i = 0; i < table.Length; i++)
            {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                table[i] = z ^ (z >> 31);
            }
            return table;
        }

        private static string Hex(byte[] hash)
        {
            var text = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) text.Append(b.ToString("x2"));
            return text.ToString();
        }
    }
}
