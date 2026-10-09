using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Streams all research data to disk while the session runs, so a crash or a
/// removed headset never loses more than one second of data.
///
/// Output: persistentDataPath/sessions/&lt;participant&gt;_&lt;timestamp&gt;/
///   meta.json        written at start (device, build, audio settings, config)
///   trajectory.csv   head and body pose + nearest sound source, at trajectoryHz
///   events.csv       discrete events (zone enter/exit, physical contact, confirm, stage)
///   summary.json     written at the end (or marked completed=false on early quit)
///
/// Created lazily by the first caller of <see cref="Instance"/>; nothing to wire in the scene.
/// </summary>
public sealed class ResearchLogger : MonoBehaviour
{
    private static ResearchLogger instance;
    public static ResearchLogger Instance
    {
        get
        {
            if (!instance)
            {
                var go = new GameObject("ResearchLogger");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<ResearchLogger>();
            }
            return instance;
        }
    }

    public SessionConfig Config { get; private set; }
    public string SessionDir { get; private set; }
    public string Stage { get; private set; } = "intro";

    /// <summary>Seconds since session start (monotonic, unaffected by Time.timeScale).</summary>
    public double Now => Time.realtimeSinceStartupAsDouble - t0;

    // Counters surfaced in summary.json
    public int ZoneEnters { get; private set; }
    public int Contacts { get; private set; }
    public int ZoneEntersLeft { get; private set; }
    public int ZoneEntersRight { get; private set; }
    public int ZoneEntersCenter { get; private set; }

    /// <summary>World x of the mirror plane when the maze is mirrored (NaN otherwise). Set by the flow script.</summary>
    public float MirrorPlaneX { get; set; } = float.NaN;

    /// <summary>Seconds spent in the training room. Set by the flow script.</summary>
    public float TrainingSeconds { get; set; } = float.NaN;

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly char[] CsvSpecial = { ',', '"', '\n', '\r' };

    private double t0;
    private StreamWriter trajectory;
    private StreamWriter events;
    private double nextSample;
    private double nextFlush;
    private bool ended;

    private void Awake()
    {
        if (instance && instance != this) { Destroy(gameObject); return; }
        instance = this;

        Config = SessionConfig.LoadOrCreate();
        t0 = Time.realtimeSinceStartupAsDouble;

        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", Inv);
        string safeId = string.Concat(Config.participantId.Split(Path.GetInvalidFileNameChars()));
        SessionDir = Path.Combine(Application.persistentDataPath, "sessions", $"{safeId}_{stamp}");
        Directory.CreateDirectory(SessionDir);

        trajectory = Open("trajectory.csv",
            "t_s,stage,head_x,head_y,head_z,head_yaw_deg,head_pitch_deg,head_roll_deg," +
            "body_x,body_y,body_z,nearest_source,nearest_dist_m,nearest_azimuth_deg,sources_inside");
        events = Open("events.csv", "t_s,stage,event,subject,value,x,y,z,detail");

        WriteMeta(stamp);
        LogEvent("session_start", Config.participantId, Config.condition);
        Debug.Log($"[ResearchLogger] Session dir: {SessionDir}");
    }

    private StreamWriter Open(string file, string header)
    {
        var w = new StreamWriter(Path.Combine(SessionDir, file), false, new UTF8Encoding(false));
        w.WriteLine(header);
        return w;
    }

    private void WriteMeta(string stamp)
    {
        var m = new SessionMeta
        {
            participantId = Config.participantId,
            condition = Config.condition,
            notes = Config.notes,
            startedLocal = DateTime.Now.ToString("o", Inv),
            startedUtc = DateTime.UtcNow.ToString("o", Inv),
            sessionStamp = stamp,
            appVersion = Application.version,
            productName = Application.productName,
            unityVersion = Application.unityVersion,
            platform = Application.platform.ToString(),
            deviceModel = SystemInfo.deviceModel,
            deviceName = SystemInfo.deviceName,
            xrDevice = XRSettings.loadedDeviceName,
            spatializerPlugin = AudioSettings.GetSpatializerPluginName(),
            audioSampleRate = AudioSettings.outputSampleRate,
            audioSpeakerMode = AudioSettings.speakerMode.ToString(),
            trajectoryHz = Config.trajectoryHz,
            noiseSeed = Config.noiseSeed,
            noiseColor = Config.noiseColor,
            noiseAmplitude = Config.noiseAmplitude,
            randomizeNoisePhase = Config.randomizeNoisePhase,
            soundMinDistance = Config.soundMinDistance,
            soundMaxDistance = Config.soundMaxDistance,
            sonification = Config.sonification,
            spatialize = Config.spatialize,
            spatializerActive = Config.spatialize && !string.IsNullOrEmpty(AudioSettings.GetSpatializerPluginName()),
            pulseMinHz = Config.pulseMinHz,
            pulseMaxHz = Config.pulseMaxHz,
            mazeMirror = Config.mazeMirror,
            volumeCalibration = Config.volumeCalibration,
            startVolume = Config.startVolume,
            trainingHaptics = Config.trainingHaptics,
            mazeHaptics = Config.mazeHaptics,
            minTrainingSeconds = Config.minTrainingSeconds,
            headPushback = Config.headPushback,
        };
        File.WriteAllText(Path.Combine(SessionDir, "meta.json"), JsonUtility.ToJson(m, true));
    }

    private void Update()
    {
        if (ended) return;
        double now = Now;

        if (now >= nextSample)
        {
            nextSample = now + 1.0 / Config.trajectoryHz;
            SampleTrajectory(now);
        }

        if (now >= nextFlush)
        {
            nextFlush = now + 1.0;
            Flush();
        }
    }

    private void SampleTrajectory(double now)
    {
        Transform head = GameData.playerHead;
        Transform body = GameData.playerBody;
        if (!head) return;

        Vector3 hp = head.position;
        Vector3 e = head.rotation.eulerAngles;
        Vector3 bp = body ? body.position : hp;

        string nearestName = "";
        float nearestDist = float.NaN;
        float nearestAz = float.NaN;
        int inside = 0;

        var cs = CollisionSound.Active;
        if (cs != null)
        {
            nearestName = cs.NearestName;
            nearestDist = cs.NearestDistance;
            nearestAz = cs.NearestAzimuthDeg;
            inside = cs.InsideCount;
        }

        trajectory.WriteLine(string.Join(",",
            F(now), Stage,
            F(hp.x), F(hp.y), F(hp.z),
            F(Wrap(e.y)), F(Wrap(e.x)), F(Wrap(e.z)),
            F(bp.x), F(bp.y), F(bp.z),
            Csv(nearestName), F(nearestDist), F(nearestAz), inside.ToString(Inv)));
    }

    /// <summary>Record a discrete event. Position defaults to the head position.</summary>
    public void LogEvent(string type, string subject = "", string detail = "", float value = float.NaN, Vector3? position = null)
    {
        if (ended) return;
        Vector3 p = position ?? (GameData.playerHead ? GameData.playerHead.position : Vector3.zero);
        events.WriteLine(string.Join(",",
            F(Now), Stage, Csv(type), Csv(subject), F(value), F(p.x), F(p.y), F(p.z), Csv(detail)));
        events.Flush();
    }

    /// <param name="azimuthDeg">Signed angle from head forward to the source, negative = left.</param>
    public void LogZoneEnter(string source, float azimuthDeg, Vector3 sourcePos)
    {
        ZoneEnters++;
        string side = azimuthDeg < -10f ? "left" : (azimuthDeg > 10f ? "right" : "center");
        if (side == "left") ZoneEntersLeft++;
        else if (side == "right") ZoneEntersRight++;
        else ZoneEntersCenter++;
        LogEvent("zone_enter", source, side, azimuthDeg, sourcePos);
    }

    public void LogZoneExit(string source, Vector3 sourcePos) => LogEvent("zone_exit", source, "", float.NaN, sourcePos);

    public void LogContact(string colliderName, Vector3 point, float azimuthDeg)
    {
        Contacts++;
        LogEvent("contact", colliderName, "", azimuthDeg, point);
    }

    public void SetStage(string stage)
    {
        if (stage == Stage) return;
        LogEvent("stage_change", stage, Stage);
        Stage = stage;
    }

    /// <summary>Write summary.json and close the files. Safe to call once; later calls are ignored.</summary>
    public void EndSession(bool completed, float mazeTimeS, float mazeDistanceM, float totalDistanceM)
    {
        if (ended) return;
        LogEvent(completed ? "session_end" : "session_abort");

        var s = new SessionSummary
        {
            participantId = Config.participantId,
            condition = Config.condition,
            completed = completed,
            sessionSeconds = (float)Now,
            mazeTimeSeconds = mazeTimeS,
            mazeDistanceMeters = mazeDistanceM,
            totalDistanceMeters = totalDistanceM,
            zoneEnters = ZoneEnters,
            zoneEntersLeft = ZoneEntersLeft,
            zoneEntersRight = ZoneEntersRight,
            zoneEntersCenter = ZoneEntersCenter,
            physicalContacts = Contacts,
            trainingSeconds = TrainingSeconds,
            listenerVolume = AudioListener.volume,
            mirrorPlaneX = MirrorPlaneX,
            sonification = Config.sonification,
            spatialize = Config.spatialize,
            mazeMirror = Config.mazeMirror,
            endedUtc = DateTime.UtcNow.ToString("o", Inv),
        };
        File.WriteAllText(Path.Combine(SessionDir, "summary.json"), JsonUtility.ToJson(s, true));

        ended = true;
        Flush();
        trajectory.Dispose();
        events.Dispose();
        Debug.Log($"[ResearchLogger] Session saved to {SessionDir}");
    }

    /// <summary>Write an auxiliary file (e.g. layout.csv) into the session folder.</summary>
    public void WriteFile(string fileName, string content)
    {
        try { File.WriteAllText(Path.Combine(SessionDir, fileName), content, new UTF8Encoding(false)); }
        catch (Exception e) { Debug.LogWarning($"[ResearchLogger] Could not write {fileName}: {e.Message}"); }
    }

    public void Flush()
    {
        try { trajectory?.Flush(); events?.Flush(); }
        catch (Exception e) { Debug.LogWarning($"[ResearchLogger] Flush failed: {e.Message}"); }
    }

    private void OnApplicationPause(bool paused) { if (paused) Flush(); }
    private void OnApplicationFocus(bool focus) { if (!focus) Flush(); }

    private void OnApplicationQuit()
    {
        if (!ended) EndSession(false, float.NaN, float.NaN, float.NaN);
    }

    private void OnDestroy()
    {
        if (instance == this && !ended) EndSession(false, float.NaN, float.NaN, float.NaN);
    }

    // --- helpers ---
    private static string F(double v) => double.IsNaN(v) ? "" : v.ToString("0.###", Inv);
    private static float Wrap(float deg) => deg > 180f ? deg - 360f : deg;
    private static string Csv(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.IndexOfAny(CsvSpecial) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }

    [Serializable]
    private class SessionMeta
    {
        public string participantId, condition, notes, startedLocal, startedUtc, sessionStamp;
        public string appVersion, productName, unityVersion, platform, deviceModel, deviceName, xrDevice;
        public string spatializerPlugin, audioSpeakerMode;
        public int audioSampleRate;
        public float trajectoryHz, noiseAmplitude, soundMinDistance, soundMaxDistance;
        public int noiseSeed;
        public bool randomizeNoisePhase;
        public string sonification, noiseColor;
        public bool spatialize, spatializerActive, mazeMirror, volumeCalibration, trainingHaptics, mazeHaptics, headPushback;
        public float pulseMinHz, pulseMaxHz, startVolume, minTrainingSeconds;
    }

    [Serializable]
    private class SessionSummary
    {
        public string participantId, condition;
        public bool completed;
        public float sessionSeconds, mazeTimeSeconds, mazeDistanceMeters, totalDistanceMeters;
        public int zoneEnters, zoneEntersLeft, zoneEntersRight, zoneEntersCenter, physicalContacts;
        public float trainingSeconds, listenerVolume, mirrorPlaneX;
        public string sonification;
        public bool spatialize, mazeMirror;
        public string endedUtc;
    }
}
