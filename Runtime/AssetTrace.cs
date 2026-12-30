using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.SceneManagement;

namespace Zxl.AssetAnalyzer
{
    // No player startup hook. A development build opts in from its own loader.
    [Serializable] public sealed class TraceEntry
    {
        public string path, source, scene, platform, region, utc;
        public long native = -1;
        public bool success, observed;
    }

    [Serializable] public sealed class TraceFile
    {
        public string id = Guid.NewGuid().ToString("N");
        public List<TraceEntry> events = new List<TraceEntry>();
    }

    public static class AssetTrace
    {
        public static bool Enabled { get; set; }
        public static TraceFile Current { get; private set; } = new TraceFile();
        public static void Reset() { Current = new TraceFile(); }

        // Call on the main thread after loading. Supply the canonical Assets path if possible.
        public static void Record(string path, UnityEngine.Object asset, string source = "",
                                  string region = "", bool observed = false, bool? success = null)
        {
            if (!Enabled || string.IsNullOrWhiteSpace(path)) return;
            long n = asset ? Profiler.GetRuntimeMemorySizeLong(asset) : 0;
            Current.events.Add(new TraceEntry {
                path = path.Replace('\\','/'), scene = SceneManager.GetActiveScene().path,
                platform = Application.platform.ToString(), source = source, region = region,
                success = success ?? (asset != null), observed = observed,
                utc = DateTime.UtcNow.ToString("o"), native = n > 0 ? n : -1
            });
        }

        public static string Save(string path = null)
        {
            if (string.IsNullOrWhiteSpace(path))
                path = Path.Combine(Application.persistentDataPath, "trace-" + Current.id + ".json");
            File.WriteAllText(path, JsonUtility.ToJson(Current, true));
            return path;
        }
    }
}
