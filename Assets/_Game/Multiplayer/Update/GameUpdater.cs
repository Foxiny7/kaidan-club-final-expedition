using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace HakoOnna.Multiplayer
{
    // The update at launch (the user, 2026-12-04: "每次上线它们都会自动下载最新可用版本", forced, before the main menu).
    // While the house loads behind the black loading page, the game asks the server which release players should run
    // (latest.json). The same one, or no answer at all: on to the menu as it is. Another one: its manifest says which
    // files differ; the chunks this game does not already have come down (4 at a time, each checked against its
    // SHA-256, kept in _update/chunks so a broken download carries on next time), the changed files are put together in
    // _update/files and checked, and KaidanUpdater.exe (Updater~) moves them in once this game has quit, deletes the
    // files the release no longer has and starts the game again. A server that rolls back rolls the players back.
    //
    // Only a release has an update_manifest.json beside its exe (RoomServerBuild.BuildRelease): the editor, development
    // builds and older releases never update, and neither do the dedicated rooms (batch mode; Deploy~ updates those).
    // -hakoUpdateUrl <http://…/> asks another server (a test on this PC); -hakoNoUpdate skips the check.
    internal sealed class GameUpdater
    {
        internal enum Phase { Off, Checking, Current, Downloading, Ready, Failed }

        internal const ushort DownloadPort = 7800;
        internal const string UpdaterExe = "KaidanUpdater.exe";
        private const string Work = "_update";
        private const int Parallel = 4, Tries = 5;
        private static readonly TimeSpan AskTimeout = TimeSpan.FromSeconds(6), ChunkTimeout = TimeSpan.FromSeconds(90);

        private static GameUpdater current;

        private readonly string root, baseUrl;
        // Application.version, read on the main thread (the check runs on another).
        private readonly string running = Application.version;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private volatile Phase phase = Phase.Checking;
        private long done, total;
        private string failure;

        private GameUpdater(string root, string baseUrl)
        {
            this.root = root;
            this.baseUrl = baseUrl;
        }

        internal Phase State => phase;
        // Bytes come down so far, and to come in all (the gzipped chunks).
        internal long Done => Interlocked.Read(ref done);
        internal long Total => Interlocked.Read(ref total);
        internal string Failure => failure;
        internal string NewVersion { get; private set; }
        // The server's update notes (UpdateNotes), once the check has them; null without.
        internal UpdateNotes ServerNotes { get; private set; }

        // GameMenu, as it is built: the check starts, or Phase.Off if this build never updates.
        internal static GameUpdater Begin()
        {
            if (current != null) return current;
            string root = null, url = null;
            bool on = !Application.isEditor && !Application.isBatchMode && Array.IndexOf(Environment.GetCommandLineArgs(), "-hakoNoUpdate") < 0;
            if (on)
            {
                root = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
                on = File.Exists(Path.Combine(root, UpdateManifest.FileName));
            }
            if (on)
            {
                url = LocalSession.Argument("-hakoUpdateUrl").Trim();
                if (url.Length == 0) url = "http://" + RoomServer.Address + ":" + DownloadPort + "/";
                if (!url.EndsWith("/")) url += "/";
            }
            current = new GameUpdater(root, url);
            if (!on)
            {
                current.phase = Phase.Off;
                return current;
            }
            current.Run();
            return current;
        }

        // The menu's 重试 after a failure.
        internal void Retry()
        {
            if (phase != Phase.Failed) return;
            failure = null;
            Interlocked.Exchange(ref done, 0);
            phase = Phase.Checking;
            Run();
        }

        private void Run() => Task.Run(async () =>
        {
            try { await Check(); }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                failure = e.Message;
                Debug.LogWarning("[Hako Update] " + e);
                phase = Phase.Failed;
            }
        });

        private async Task Check()
        {
            using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
            {
                UpdateLatest latest;
                try
                {
                    var text = await GetText(http, UpdateLatest.FileName, AskTimeout);
                    latest = JsonUtility.FromJson<UpdateLatest>(text);
                }
                catch (Exception e) when (!(e is OperationCanceledException) || !stop.IsCancellationRequested)
                {
                    // No server: the rooms are not there either, but the game still starts (the user, 2026-12-04).
                    Debug.Log("[Hako Update] No answer from " + baseUrl + " (" + e.Message + "); starting as " + running + ".");
                    CleanWork(all: false);
                    phase = Phase.Current;
                    return;
                }
                if (latest == null || string.IsNullOrEmpty(latest.version) || latest.version == running)
                {
                    Debug.Log("[Hako Update] " + running + " is the release to run.");
                    await FetchNotes(http);
                    CleanWork(all: true);
                    phase = Phase.Current;
                    return;
                }
                NewVersion = latest.version;
                Debug.Log("[Hako Update] " + running + " → " + latest.version);
                phase = Phase.Downloading;

                var manifest = UpdateManifest.Parse(await GetText(http, latest.manifest, TimeSpan.FromSeconds(60)));
                if (manifest.version != latest.version) throw new InvalidDataException("the manifest is for " + manifest.version);
                UpdateManifest old = null;
                try { old = UpdateManifest.Parse(File.ReadAllText(Path.Combine(root, UpdateManifest.FileName), Encoding.UTF8)); }
                catch (Exception e) { Debug.LogWarning("[Hako Update] This game's own manifest can't be read (" + e.Message + "): everything comes down."); }
                await Fetch(http, manifest, old);
            }
        }

        // notes.txt beside latest.json (Deploy~): corrected there after a release too. Without it, the game's own copy.
        private async Task FetchNotes(HttpClient http)
        {
            try
            {
                var notes = UpdateNotes.Parse(await GetText(http, UpdateNotes.FileName, AskTimeout));
                if (notes.releases.Count > 0) ServerNotes = notes;
            }
            catch (Exception e) when (!(e is OperationCanceledException) || !stop.IsCancellationRequested)
            {
                Debug.Log("[Hako Update] No update notes from the server (" + e.Message + ").");
            }
        }

        private async Task Fetch(HttpClient http, UpdateManifest manifest, UpdateManifest old)
        {
            var work = Path.Combine(root, Work);
            var chunkDir = Path.Combine(work, "chunks");
            var filesDir = Path.Combine(work, "files");
            Directory.CreateDirectory(chunkDir);
            if (Directory.Exists(filesDir)) Directory.Delete(filesDir, true);
            Directory.CreateDirectory(filesDir);

            // What this game already has, by chunk: only from files that are still the size its manifest says.
            var local = new Dictionary<string, (string path, long at, int n)>();
            var oldByPath = old?.ByPath() ?? new Dictionary<string, UpdateFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in oldByPath.Values)
            {
                var full = Path.Combine(root, file.path);
                if (!File.Exists(full) || new FileInfo(full).Length != file.size) continue;
                long at = 0;
                foreach (var chunk in file.chunks)
                {
                    if (!local.ContainsKey(chunk.h)) local[chunk.h] = (full, at, chunk.n);
                    at += chunk.n;
                }
            }

            var changed = new List<UpdateFile>();
            foreach (var file in manifest.files)
            {
                var full = Path.Combine(root, file.path);
                bool same = oldByPath.TryGetValue(file.path, out var was) && was.sha256 == file.sha256 &&
                            File.Exists(full) && new FileInfo(full).Length == file.size;
                if (!same) changed.Add(file);
            }
            var wanted = new Dictionary<string, UpdateChunk>();
            foreach (var file in changed)
                foreach (var chunk in file.chunks)
                    if (!local.ContainsKey(chunk.h) && !wanted.ContainsKey(chunk.h)) wanted[chunk.h] = chunk;
            Interlocked.Exchange(ref total, wanted.Values.Sum(chunk => (long)chunk.z));
            Debug.Log("[Hako Update] " + changed.Count + " files change; " + wanted.Count + " chunks (" + Total / 1048576 + " MB) to download.");

            // Down, Parallel at a time; chunks already in _update/chunks from an earlier try are kept.
            var queue = new Queue<UpdateChunk>(wanted.Values);
            async Task Worker()
            {
                while (true)
                {
                    UpdateChunk chunk;
                    lock (queue)
                    {
                        if (queue.Count == 0) return;
                        chunk = queue.Dequeue();
                    }
                    await Download(http, chunk, chunkDir);
                }
            }
            await Task.WhenAll(Enumerable.Range(0, Parallel).Select(_ => Worker()));

            // Put the changed files together and check them.
            foreach (var file in changed)
            {
                stop.Token.ThrowIfCancellationRequested();
                var target = Path.Combine(filesDir, file.path);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var sha = SHA256.Create())
                using (var output = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    foreach (var chunk in file.chunks)
                    {
                        var bytes = LocalChunk(local, chunk) ?? await LoadOrDownload(http, chunk, chunkDir);
                        sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
                        output.Write(bytes, 0, bytes.Length);
                    }
                    sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    if (Hex(sha.Hash) != file.sha256) throw new InvalidDataException("a rebuilt file does not check out: " + file.path);
                }
            }
            File.WriteAllText(Path.Combine(filesDir, UpdateManifest.FileName), JsonUtility.ToJson(manifest), new UTF8Encoding(false));

            // The files this release no longer has (only ones the last release listed: nothing of the player's own).
            var keep = new HashSet<string>(manifest.files.Select(file => file.path), StringComparer.OrdinalIgnoreCase);
            var plan = new StringBuilder();
            plan.Append(manifest.version).Append('\n').Append(manifest.exe ?? "KaidanClub.exe").Append('\n');
            foreach (var path in oldByPath.Keys)
                if (!keep.Contains(path) && UpdateManifest.SafePath(path)) plan.Append("D\t").Append(path).Append('\n');
            File.WriteAllText(Path.Combine(work, "plan.txt"), plan.ToString(), new UTF8Encoding(false));
            Debug.Log("[Hako Update] " + manifest.version + " is ready to go in.");
            phase = Phase.Ready;
        }

        // A chunk this game has in one of its files, if it reads back right.
        private static byte[] LocalChunk(Dictionary<string, (string path, long at, int n)> local, UpdateChunk chunk)
        {
            if (!local.TryGetValue(chunk.h, out var place)) return null;
            try
            {
                var bytes = new byte[place.n];
                using (var input = new FileStream(place.path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    input.Position = place.at;
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int got = input.Read(bytes, read, bytes.Length - read);
                        if (got <= 0) return null;
                        read += got;
                    }
                }
                return Sha(bytes) == chunk.h ? bytes : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        private async Task<byte[]> LoadOrDownload(HttpClient http, UpdateChunk chunk, string chunkDir)
        {
            var bytes = Stored(chunk, chunkDir);
            if (bytes != null) return bytes;
            // Counted on top: a chunk the game thought it had but that did not read back right.
            Interlocked.Add(ref total, chunk.z);
            await Download(http, chunk, chunkDir);
            return Stored(chunk, chunkDir) ?? throw new InvalidDataException("chunk " + chunk.h + " is missing");
        }

        private static byte[] Stored(UpdateChunk chunk, string chunkDir)
        {
            var path = Path.Combine(chunkDir, chunk.h);
            if (!File.Exists(path)) return null;
            var bytes = File.ReadAllBytes(path);
            return bytes.Length == chunk.n && Sha(bytes) == chunk.h ? bytes : null;
        }

        private async Task Download(HttpClient http, UpdateChunk chunk, string chunkDir)
        {
            if (Stored(chunk, chunkDir) != null)
            {
                Interlocked.Add(ref done, chunk.z);
                return;
            }
            for (int attempt = 1; ; attempt++)
            {
                long counted = 0;
                try
                {
                    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
                    {
                        timeout.CancelAfter(ChunkTimeout);
                        using (var response = await http.GetAsync(baseUrl + "chunks/" + chunk.h + ".bin", HttpCompletionOption.ResponseHeadersRead, timeout.Token))
                        {
                            response.EnsureSuccessStatusCode();
                            var packed = new MemoryStream(chunk.z);
                            using (var body = await response.Content.ReadAsStreamAsync())
                            {
                                var buffer = new byte[1 << 15];
                                int got;
                                while ((got = await body.ReadAsync(buffer, 0, buffer.Length, timeout.Token)) > 0)
                                {
                                    packed.Write(buffer, 0, got);
                                    counted += got;
                                    Interlocked.Add(ref done, got);
                                }
                            }
                            packed.Position = 0;
                            var bytes = new byte[chunk.n];
                            using (var unzip = new GZipStream(packed, CompressionMode.Decompress))
                            {
                                int read = 0;
                                while (read < bytes.Length)
                                {
                                    int got2 = unzip.Read(bytes, read, bytes.Length - read);
                                    if (got2 <= 0) break;
                                    read += got2;
                                }
                                if (read != bytes.Length || unzip.ReadByte() >= 0) throw new InvalidDataException("wrong length");
                            }
                            if (Sha(bytes) != chunk.h) throw new InvalidDataException("wrong hash");
                            var path = Path.Combine(chunkDir, chunk.h);
                            File.WriteAllBytes(path + ".part", bytes);
                            if (File.Exists(path)) File.Delete(path);
                            File.Move(path + ".part", path);
                            // What came down over or under the listed size still counts as the listed size.
                            Interlocked.Add(ref done, chunk.z - counted);
                            return;
                        }
                    }
                }
                catch (Exception e) when (!stop.IsCancellationRequested && attempt < Tries &&
                                          (e is HttpRequestException || e is IOException || e is InvalidDataException || e is OperationCanceledException))
                {
                    Interlocked.Add(ref done, -counted);
                    Debug.LogWarning("[Hako Update] chunk " + chunk.h.Substring(0, 12) + " try " + attempt + ": " + e.Message);
                    await Task.Delay(1000 * attempt);
                }
                catch
                {
                    Interlocked.Add(ref done, -counted);
                    throw;
                }
            }
        }

        private async Task<string> GetText(HttpClient http, string relative, TimeSpan limit)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                timeout.CancelAfter(limit);
                // No cached copy of what changes with every release.
                using (var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + relative))
                {
                    request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                    using (var response = await http.SendAsync(request, timeout.Token))
                    {
                        response.EnsureSuccessStatusCode();
                        return await response.Content.ReadAsStringAsync();
                    }
                }
            }
        }

        // Ready: KaidanUpdater.exe (the new one, if the release brings one) is started from a copy in _update, so that it
        // can replace its own file, and this game quits. False if it could not be started (Failure says why).
        internal bool Install()
        {
            if (phase != Phase.Ready) return false;
            try
            {
                var work = Path.Combine(root, Work);
                var source = Path.Combine(work, "files", UpdaterExe);
                if (!File.Exists(source)) source = Path.Combine(root, UpdaterExe);
                var runner = Path.Combine(work, "KaidanUpdater.run.exe");
                File.Copy(source, runner, true);
                var start = new ProcessStartInfo(runner,
                    "--pid " + Process.GetCurrentProcess().Id + " --root \"" + root.TrimEnd('\\') + "\"")
                {
                    UseShellExecute = false,
                    WorkingDirectory = work,
                };
                Process.Start(start);
                Debug.Log("[Hako Update] The updater runs; the game quits.");
                return true;
            }
            catch (Exception e)
            {
                failure = e.Message;
                Debug.LogWarning("[Hako Update] The updater could not start: " + e);
                phase = Phase.Failed;
                return false;
            }
        }

        // No update to finish: what an earlier one left goes (all: the chunks as well; not all: they stay for when the
        // server can be reached again).
        private void CleanWork(bool all)
        {
            var work = Path.Combine(root, Work);
            if (!Directory.Exists(work)) return;
            try
            {
                if (all) Directory.Delete(work, true);
                else if (Directory.Exists(Path.Combine(work, "files"))) Directory.Delete(Path.Combine(work, "files"), true);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                Debug.Log("[Hako Update] _update stays for now: " + e.Message);
            }
        }

        // Quitting during the download.
        internal static void Abandon()
        {
            current?.stop.Cancel();
        }

        private static string Sha(byte[] bytes)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes));
        }

        private static string Hex(byte[] hash)
        {
            var text = new StringBuilder(hash.Length * 2);
            foreach (var b in hash) text.Append(b.ToString("x2"));
            return text.ToString();
        }
    }
}
