// English-commented version generated 2025-10-15 11:44
// Original author comments localized to English. Functional code unchanged.
// If you prefer bilingual comments, you can keep both languages side-by-side.

using System.Linq;
using System.Collections.Generic;
using UnityEngine;

public class Evaluator : MonoBehaviour
{
    [System.Serializable]
    public class DefenderMetrics
    {
        [Tooltip("Reference to DefenderAgent in the scene")]
        public DefenderAgent agent;

        [Tooltip("Total path length (m)")]
        public float pathLength;

        [Tooltip("Accumulated |Δyaw| (deg)")]
        public float totalHeadingChangeDeg;

        [Tooltip("Smoothness = total |Δyaw| / distance (deg/m); smaller is smoother")]
        public float smoothnessDegPerMeter;

        [Tooltip("Proxy energy: c_move*distance + c_turn*|Δyaw| + idle")]
        public float energy;
    }

    [Header("Agents (leave empty for auto-find)")]
    public DefenderAgent[] agents;

    [Header("Sampling & Energy Settings")]
    public bool trackMetrics = true;
    [Tooltip("Sampling interval for position/heading (seconds)")]
    public float sampleDt = 0.10f;
    [Tooltip("Energy cost per meter (relative units)")]
    public float energyPerMeter = 1.0f;
    [Tooltip("Energy cost per degree of rotation")]
    public float energyPerDeg = 0.02f;
    [Tooltip("Idle cost per second (when barely moving)")]
    public float idleEnergyPerSecond = 0.02f;
    [Tooltip("Threshold to be considered moving (meters) for a sample")]
    public float moveEps = 1e-3f;

    [Header("Metrics (per-defender)")]
    public List<DefenderMetrics> metrics = new List<DefenderMetrics>();

    [Header("Metrics (team, auto)")]
    [Tooltip("Average smoothness (deg/m) across all defenders")]
    public float meanSmoothnessDegPerMeter;
    [Tooltip("Average energy across all defenders")]
    public float meanEnergy;
    [Tooltip("Total combined distance of all defenders (m)")]
    public float teamTotalDistance;
    [Tooltip("Average time between captures (seconds) for the team")]
    public float meanTimeToCapture;

    // ---------- Internal ----------
    private class SampleState
    {
        public Vector3 lastPos;
        public Vector3 lastFwd;
        public bool initialized;
        public float sampleAcc;
        public int lastEpisodeSeen;
        public int prevInterceptCount;
    }
    private readonly Dictionary<DefenderAgent, SampleState> _state =
        new Dictionary<DefenderAgent, SampleState>();

    // team time-to-capture aggregator
    private int _teamCaptureCount = 0;
    private float _sumCaptureIntervals = 0f;
    private float _lastCaptureTime = 0f;

    void Awake()
    {
        AutoFindAgentsIfEmpty();
        BuildMetricsOnce();
        _lastCaptureTime = Time.time;
    }

    void Update()
    {
        if (!trackMetrics || agents == null || agents.Length == 0) return;

        // Auto-reset if a new episode starts
        for (int i = 0; i < agents.Length; i++)
        {
            var a = agents[i];
            if (a == null) continue;
            var st = GetState(a);
            if (st.lastEpisodeSeen != a.CurrentEpisode)
            {
                st.lastEpisodeSeen = a.CurrentEpisode;
                ResetMetricsForIndex(i);
                // reset team capture aggregator
                _teamCaptureCount = 0;
                _sumCaptureIntervals = 0f;
                _lastCaptureTime = Time.time;
                meanTimeToCapture = 0f;
            }
        }

        // Sample motion + update distance/energy/smoothness
        SampleLoop(Time.deltaTime);

        // Watch increases in InterceptCount → update Mean Time To Capture
        UpdateMeanTimeToCapture();
    }

    // -------- Core sampling --------
    private void SampleLoop(float dt)
    {
        float teamSmoothSum = 0f;
        float teamEnergySum = 0f;
        float teamDistSum = 0f;
        int alive = 0;

        for (int i = 0; i < agents.Length; i++)
        {
            var a = agents[i];
            var m = metrics[i];
            if (a == null || m == null) continue;

            var st = GetState(a);
            st.sampleAcc += dt;
            if (st.sampleAcc < sampleDt) continue;
            st.sampleAcc = 0f;

            Vector3 pos = a.transform.position;

            // forward vector projected onto XZ plane for yaw
            Vector3 fwd = a.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude > 1e-9f) fwd.Normalize();

            if (!st.initialized)
            {
                st.initialized = true;
                st.lastPos = pos;
                st.lastFwd = (fwd.sqrMagnitude > 0f) ? fwd : a.transform.forward;
                continue;
            }

            float dist = Vector3.Distance(pos, st.lastPos);
            float dYaw = Vector3.SignedAngle(st.lastFwd, fwd, Vector3.up);
            float dYawAbs = Mathf.Abs(dYaw);

            // ---- UPDATE WITHOUT REASSIGNING LIST (anti-flicker) ----
            m.pathLength += dist;
            m.totalHeadingChangeDeg += dYawAbs;
            m.smoothnessDegPerMeter = (m.pathLength > 1e-6f)
                ? (m.totalHeadingChangeDeg / m.pathLength)
                : 0f;

            float moveCost = energyPerMeter * dist;
            float turnCost = energyPerDeg * dYawAbs;
            float idleCost = (dist < moveEps) ? (idleEnergyPerSecond * sampleDt) : 0f;
            m.energy += moveCost + turnCost + idleCost;

            // commit sample state
            st.lastPos = pos;
            st.lastFwd = fwd;

            teamSmoothSum += m.smoothnessDegPerMeter;
            teamEnergySum += m.energy;
            teamDistSum += m.pathLength;
            alive++;
        }

        meanSmoothnessDegPerMeter = (alive > 0) ? teamSmoothSum / alive : 0f;
        meanEnergy = (alive > 0) ? teamEnergySum / alive : 0f;
        teamTotalDistance = teamDistSum;
    }

    private void UpdateMeanTimeToCapture()
    {
        int totalDeltaCaptures = 0;

        foreach (var a in agents)
        {
            if (a == null) continue;
            var st = GetState(a);
            int nowCount = a.InterceptCount;
            int delta = nowCount - st.prevInterceptCount;
            if (delta > 0)
            {
                totalDeltaCaptures += delta;
                st.prevInterceptCount = nowCount;
            }
        }

        if (totalDeltaCaptures > 0)
        {
            float now = Time.time;
            float interval = now - _lastCaptureTime;
            // jika >1 capture sejak sampel terakhir, bagi rata intervalnya
            float perCapture = interval / totalDeltaCaptures;

            _sumCaptureIntervals += perCapture * totalDeltaCaptures;
            _teamCaptureCount += totalDeltaCaptures;
            meanTimeToCapture = (_teamCaptureCount > 0) ? (_sumCaptureIntervals / _teamCaptureCount) : 0f;

            _lastCaptureTime = now;
        }
    }

    // -------- Utilities --------
    private void AutoFindAgentsIfEmpty()
    {
        if (agents == null || agents.Length == 0)
        {
            agents = FindObjectsOfType<DefenderAgent>()
                     .OrderBy(a => a.name)
                     .ToArray();
        }
    }

    private void BuildMetricsOnce()
    {
        metrics = new List<DefenderMetrics>();
        _state.Clear();

        foreach (var a in agents)
        {
            var dm = new DefenderMetrics { agent = a };
            metrics.Add(dm);
            if (a != null)
                _state[a] = new SampleState { lastEpisodeSeen = a.CurrentEpisode, prevInterceptCount = a.InterceptCount };
        }

        meanSmoothnessDegPerMeter = 0f;
        meanEnergy = 0f;
        teamTotalDistance = 0f;
        meanTimeToCapture = 0f;
        _teamCaptureCount = 0;
        _sumCaptureIntervals = 0f;
    }

    private SampleState GetState(DefenderAgent a)
    {
        if (a == null) return new SampleState();
        if (!_state.TryGetValue(a, out var st))
        {
            st = new SampleState { lastEpisodeSeen = a.CurrentEpisode, prevInterceptCount = a.InterceptCount };
            _state[a] = st;
        }
        return st;
    }

    private void ResetMetricsForIndex(int idx)
    {
        if (idx < 0 || idx >= metrics.Count) return;

        var m = metrics[idx];
        if (m == null) return;

        m.pathLength = 0f;
        m.totalHeadingChangeDeg = 0f;
        m.smoothnessDegPerMeter = 0f;
        m.energy = 0f;

        var a = agents[idx];
        if (a != null)
        {
            var st = GetState(a);
            st.initialized = false;
            st.sampleAcc = 0f;
            st.prevInterceptCount = a.InterceptCount;
        }

        meanSmoothnessDegPerMeter = 0f;
        meanEnergy = 0f;
        teamTotalDistance = 0f;
    }

    [ContextMenu("Reset All Metrics Now")]
    public void ResetAllMetrics()
    {
        for (int i = 0; i < agents.Length; i++)
            ResetMetricsForIndex(i);

        _teamCaptureCount = 0;
        _sumCaptureIntervals = 0f;
        _lastCaptureTime = Time.time;
        meanTimeToCapture = 0f;
    }

    [ContextMenu("Re-Autofind Agents & Rebuild Metrics")]
    public void Rebuild()
    {
        AutoFindAgentsIfEmpty();
        BuildMetricsOnce();
        _lastCaptureTime = Time.time;
    }
}
