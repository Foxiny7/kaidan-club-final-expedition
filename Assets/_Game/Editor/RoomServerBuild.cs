using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using HakoOnna.Multiplayer;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace HakoOnna.EditorTools
{
    // The builds for the game's own server (Docs/HakoOnna_UI_Proposal.md 10.9). In batch mode, -executeMethod with
    //   HakoOnna.EditorTools.RoomServerBuild.BuildCheck    a development build in Builds/RoomCheck, to try rooms on this
    //                                                      PC (GameMenu.RoomShots.cs)
    //   HakoOnna.EditorTools.RoomServerBuild.BuildRelease  a release in Builds/Release/<version>, with
    //       KaidanClub_<version>.zip        for the players: unzip anywhere and run KaidanClub.exe; it updates itself
    //                                       at launch from then on (GameUpdater, ReleaseUpdate)
    //       update/manifest.json            what Deploy~/Ship-Release.ps1 publishes, with Builds/Release/_chunks
    //       KaidanClubServer_<version>.zip  for the server: the same game, and the scripts in Assets/_Game/Server~
    //                                       that install it and keep its rooms running (说明.txt there says what to do)
    // Only the release has the English name (the user, 2026-12-04, UI proposal 11.13): the development builds, the
    // shot scripts and the code keep HakoOnna until after the first release ("上线后再改").
    // A release has a version of its own (Application.version, such as 0.1.0-261204.0230), and a room only lets in
    // players with the same one, so the server and every player run the same release.
    public static class RoomServerBuild
    {
        private const string CheckPath = "Builds/RoomCheck/HakoOnna.exe";
        private const string ReleaseName = "KaidanClub";
        private const string ReleaseFolder = "Builds/Release";
        private const string ServerScripts = "Assets/_Game/Server~";

        [MenuItem("Hako/Server/Build room check (development)")]
        public static void BuildCheck() => Build(CheckPath, BuildOptions.Development);

        [MenuItem("Hako/Server/Build release and server package")]
        public static void BuildRelease()
        {
            var plain = PlayerSettings.bundleVersion;
            var version = plain + "-" + DateTime.Now.ToString("yyMMdd.HHmm", CultureInfo.InvariantCulture);
            var folder = Path.Combine(ReleaseFolder, version);
            var game = Path.Combine(folder, ReleaseName);
            // The update notes' [next] block becomes this release's (UpdateNotes); back as it was if the build fails.
            var notesBefore = File.ReadAllText(NotesPath, Encoding.UTF8);
            var notes = UpdateNotes.Stamp(notesBefore, version, DateTime.Now);
            if (notes != null) WriteNotes(notes);
            else
            {
                notes = notesBefore;
                Debug.LogWarning("[Hako Server] " + NotesPath + " has no [next] block: this release brings no update notes of its own.");
            }
            bool built = false;
            try
            {
                // Only for this build: the project keeps its plain version.
                PlayerSettings.bundleVersion = version;
                // Uncompressed: the house's assets in files of their own (no single data.unity3d), so an update only
                // brings the chunks that changed (ReleaseUpdate). The zips compress them for the first download.
                Build(Path.Combine(game, ReleaseName + ".exe"), BuildOptions.None);
                built = true;
            }
            finally
            {
                PlayerSettings.bundleVersion = plain;
                if (!built && !ReferenceEquals(notes, notesBefore)) WriteNotes(notesBefore);
            }
            // KaidanUpdater.exe, the chunks and update_manifest.json (the update at launch, GameUpdater).
            ReleaseUpdate.Prepare(game, ReleaseName + ".exe", version, folder);
            // The notes for the download server (Deploy~ puts them beside latest.json), with a BOM for any reader.
            File.WriteAllText(Path.Combine(folder, "update", UpdateNotes.FileName), notes, new UTF8Encoding(true));

            var players = Path.Combine(folder, ReleaseName + "_" + version + ".zip");
            using (var zip = NewZip(players))
                AddFolder(zip, game, ReleaseName + "/");
            var server = Path.Combine(folder, ReleaseName + "Server_" + version + ".zip");
            using (var zip = NewZip(server))
            {
                AddFolder(zip, game, "Game/");
                foreach (var file in Directory.GetFiles(ServerScripts))
                    AddFile(zip, file, Path.GetFileName(file));
                var entry = zip.CreateEntry("version.txt");
                using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                    writer.Write(version);
            }
            Debug.Log("[Hako Server] Release " + version + ": " + Path.GetFullPath(players) + " (" + Megabytes(players) +
                      "), " + Path.GetFullPath(server) + " (" + Megabytes(server) + ")");
        }

        private const string NotesPath = "Assets/_Game/Localization/Resources/" + UpdateNotes.Resource + ".txt";

        private static void WriteNotes(string text)
        {
            File.WriteAllText(NotesPath, text, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(NotesPath, ImportAssetOptions.ForceUpdate);
        }

        private static void Build(string path, BuildOptions options)
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                // The studio logo first (servers and test launches go straight past it, StudioLogo).
                scenes = StudioLogoSetup.WithLogo(PhaseOneSetup.ScenePath, LocalSession.HouseScene),
                locationPathName = path,
                target = BuildTarget.StandaloneWindows64,
                options = options,
            });
            if (report == null || report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("[Hako Server] The build failed: " + path);
            Debug.Log("[Hako Server] Built " + Path.GetFullPath(path) + ", version " + PlayerSettings.bundleVersion);
        }

        // Names in UTF-8 (说明.txt, 安装或更新.cmd), which Windows' own Extract All reads.
        private static ZipArchive NewZip(string path) =>
            new ZipArchive(File.Create(path), ZipArchiveMode.Create, false, Encoding.UTF8);

        // Everything in the build but what Unity marks as not to ship (the Burst debug information).
        private static void AddFolder(ZipArchive zip, string folder, string prefix)
        {
            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                var relative = file.Substring(folder.Length).TrimStart('\\', '/').Replace('\\', '/');
                if (relative.Split('/')[0].EndsWith("_DoNotShip", StringComparison.Ordinal)) continue;
                AddFile(zip, file, prefix + relative);
            }
        }

        private static void AddFile(ZipArchive zip, string file, string name)
        {
            var entry = zip.CreateEntry(name, System.IO.Compression.CompressionLevel.Optimal);
            entry.LastWriteTime = File.GetLastWriteTime(file);
            using (var from = File.OpenRead(file))
            using (var to = entry.Open())
                from.CopyTo(to);
        }

        private static string Megabytes(string file) =>
            (new FileInfo(file).Length / (1024.0 * 1024.0)).ToString("0", CultureInfo.InvariantCulture) + " MB";
    }
}
