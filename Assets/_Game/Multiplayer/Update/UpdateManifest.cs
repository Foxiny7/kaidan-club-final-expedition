using System;
using System.Collections.Generic;
using UnityEngine;

// The release build writes the manifest (Editor/ReleaseUpdate.cs).
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("HakoOnna.Game.Editor")]

namespace HakoOnna.Multiplayer
{
    // What a release is made of, for the update at launch (GameUpdater; the user, 2026-12-04: "每次上线它们都会自动下载
    // 最新可用版本"). Every file of the game folder is cut into chunks where its content says so (ReleaseUpdate in the
    // editor), so a file that changed only in places shares most of its chunks with the last release; each chunk is
    // stored once on the server, gzipped, under its SHA-256 (chunks/<sha256>.bin). The game keeps the manifest of what it
    // is (update_manifest.json beside the exe) and so knows which chunks it already has, and where.
    //
    // On the server (http://<RoomServer.Address>:7800/, IIS, Server~/Setup-Downloads.ps1):
    //   latest.json                  UpdateLatest: the release players should run
    //   manifests/<version>.json     UpdateManifest
    //   chunks/<sha256>.bin          the chunks, gzipped
    //   KaidanClub.zip               the whole game, for someone new
    [Serializable]
    internal sealed class UpdateManifest
    {
        internal const string FileName = "update_manifest.json";

        public string version;
        public string exe;
        public UpdateFile[] files;

        internal static UpdateManifest Parse(string json)
        {
            var manifest = JsonUtility.FromJson<UpdateManifest>(json);
            if (manifest == null || string.IsNullOrEmpty(manifest.version) || manifest.files == null)
                throw new FormatException("not a release manifest");
            foreach (var file in manifest.files)
            {
                if (file == null || !SafePath(file.path) || file.chunks == null)
                    throw new FormatException("a file entry is broken");
                long sum = 0;
                foreach (var chunk in file.chunks)
                {
                    if (chunk == null || !IsHash(chunk.h) || chunk.n <= 0 || chunk.z <= 0)
                        throw new FormatException("a chunk entry is broken: " + file.path);
                    sum += chunk.n;
                }
                if (sum != file.size || !IsHash(file.sha256))
                    throw new FormatException("a file's size or hash is broken: " + file.path);
            }
            return manifest;
        }

        // Relative, forward slashes, nothing that climbs out of the game folder.
        internal static bool SafePath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 260 || path.StartsWith("/") || path.Contains("\\") ||
                path.Contains(":")) return false;
            foreach (var part in path.Split('/'))
                if (part.Length == 0 || part == "." || part == "..") return false;
            return true;
        }

        internal static bool IsHash(string text)
        {
            if (text == null || text.Length != 64) return false;
            foreach (char c in text)
                if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) return false;
            return true;
        }

        internal Dictionary<string, UpdateFile> ByPath()
        {
            var map = new Dictionary<string, UpdateFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files) map[file.path] = file;
            return map;
        }
    }

    [Serializable]
    internal sealed class UpdateFile
    {
        public string path;      // relative to the game folder, forward slashes
        public long size;
        public string sha256;    // lower-case hex
        public UpdateChunk[] chunks;
    }

    [Serializable]
    internal sealed class UpdateChunk
    {
        public string h;         // SHA-256 of the chunk itself, lower-case hex
        public int n;            // its length
        public int z;            // the length of chunks/<h>.bin (gzipped) on the server
    }

    [Serializable]
    internal sealed class UpdateLatest
    {
        internal const string FileName = "latest.json";

        public string version;
        public string manifest;  // relative to the download address
        public string zip;       // the whole game, for someone new
    }
}
