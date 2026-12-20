using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Profiling;

/// <summary>Opt-in, bounded main-thread capture. Has no player-build or normal Play overhead.</summary>
public static class StutterCapture
{
    private static int lastFrame, frames, lostFrames, playerOver16, playerOver33, gcFrames;
    private static double started, duration;
    private static float maxPlayer, maxEditor, maxGc;
    private static long allocBytes;
    private static bool previousEnabled, previousEditor;
    private static readonly List<string> spikes = new List<string>(24);
    private static readonly Dictionary<int, string> names = new Dictionary<int, string>();
    public static bool Running { get; private set; }

    [MenuItem("Tools/Performance/Capture 3 Minutes")]
    public static void StartThreeMinutes() => Start(180);

    public static void Start(double seconds)
    {
        if (!EditorApplication.isPlaying) throw new InvalidOperationException("Enter Play mode first.");
        if (Running) throw new InvalidOperationException("A capture is already running.");
        EditorWindow.GetWindow(typeof(Editor).Assembly.GetType("UnityEditor.ProfilerWindow"));
        previousEnabled = Profiler.enabled;
        previousEditor = ProfilerDriver.profileEditor;
        ProfilerDriver.profileEditor = false;
        Profiler.enabled = true;
        frames = lostFrames = playerOver16 = playerOver33 = gcFrames = 0;
        maxPlayer = maxEditor = maxGc = 0;
        allocBytes = 0;
        spikes.Clear();
        names.Clear();
        duration = seconds;
        started = EditorApplication.timeSinceStartup;
        lastFrame = ProfilerDriver.lastFrameIndex;
        Running = true;
        EditorApplication.update += Tick;
    }

    private static void Tick()
    {
        if (!Running) return;
        int first = ProfilerDriver.firstFrameIndex, last = ProfilerDriver.lastFrameIndex;
        if (first > lastFrame + 1) lostFrames += first - lastFrame - 1;
        for (int f = Math.Max(first, lastFrame + 1); f <= last; f++)
        {
            using (var view = ProfilerDriver.GetRawFrameDataView(f, 0))
            {
                if (!view.valid) continue;
                frames++;
                float player = 0f, editor = 0f, gc = 0f;
                int playerEnd = -1;
                for (int i = 0; i < view.sampleCount; i++)
                {
                    int id = view.GetSampleMarkerId(i);
                    if (!names.TryGetValue(id, out string name)) names[id] = name = view.GetSampleName(i);
                    if (name == "PlayerLoop")
                    {
                        player += view.GetSampleTimeMs(i);
                        playerEnd = i + view.GetSampleChildrenCountRecursive(i);
                    }
                    else if (name == "EditorLoop") editor += view.GetSampleTimeMs(i);
                    if (i > playerEnd) continue;
                    if (name == "GC.Alloc") allocBytes += view.GetSampleMetadataAsLong(i, 0);
                    // Nested GC samples overlap; use max, never sum.
                    if (name == "GC.Collect" || name == "GarbageCollector.CollectIncremental") gc = Math.Max(gc, view.GetSampleTimeMs(i));
                }
                maxPlayer = Math.Max(maxPlayer, player);
                maxEditor = Math.Max(maxEditor, editor);
                maxGc = Math.Max(maxGc, gc);
                if (gc > 0.05f) gcFrames++;
                if (player > 16.67f) playerOver16++;
                if (player > 33.33f) playerOver33++;
                if (player > 16.67f && spikes.Count < 24)
                {
                    var detail = new StringBuilder("frame=" + f + " PlayerLoop=" + player + "ms EditorLoop=" + editor + "ms GC=" + gc + "ms");
                    for (int i = 0; i < view.sampleCount; i++)
                        if (view.GetSampleTimeMs(i) > 2f) detail.Append("\n  ").Append(view.GetSampleName(i)).Append(' ').Append(view.GetSampleTimeMs(i));
                    spikes.Add(detail.ToString());
                }
            }
        }
        lastFrame = last;
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup - started >= duration) Stop();
    }

    public static string Status() => "seconds=" + (EditorApplication.timeSinceStartup - started).ToString("F1") +
        " frames=" + frames + " lost=" + lostFrames + " maxPlayerMs=" + maxPlayer + " maxEditorMs=" + maxEditor +
        " playerOver16=" + playerOver16 + " playerOver33=" + playerOver33 + " gcFrames=" + gcFrames +
        " maxGcMs=" + maxGc + " allocBytes=" + allocBytes;

    [MenuItem("Tools/Performance/Stop Capture")]
    public static void Stop()
    {
        if (!Running) return;
        EditorApplication.update -= Tick;
        Running = false;
        Directory.CreateDirectory("Temp/Stutter");
        File.WriteAllText("Temp/Stutter/long-run.txt", Status() + "\n" + string.Join("\n", spikes));
        Profiler.enabled = previousEnabled;
        ProfilerDriver.profileEditor = previousEditor;
    }
}
