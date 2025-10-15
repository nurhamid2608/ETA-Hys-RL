// English-commented version generated 2025-10-15 11:44
// Original author comments localized to English. Functional code unchanged.
// If you prefer bilingual comments, you can keep both languages side-by-side.

using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public class EpisodeManager : MonoBehaviour
{
    [Header("Scene Refs")]
    public Transform baseZone;

    [Header("Defenders (existing in scene)")]
    public List<Transform> defenders = new List<Transform>();

    [Header("Attackers (existing in scene)")]
    public List<Transform> attackers = new List<Transform>();

    [Header("Attacker Spawn Area (world space)")]
    public Vector2 xRange = new Vector2(45f, 90f);
    public Vector2 zRange = new Vector2(-45f, 50f);
    public float attackerY = 0.5f;

    [Header("Spawn Validation")]
    public float minRespawnDistanceFromOldPos = 5f;
    public int maxRespawnTries = 60;
    public float minInterAttackerDistance = 3f;
    public LayerMask obstacleMask;
    public float obstacleSpawnCheckRadius = 1.0f;


    public float spawnRepelNudge = 0.6f;
    [Header("Facing")]
    public float attackerYawOffsetDeg = 0f;
    public float attackerYawJitterDeg = 8f;

    [Header("Assignment (for DefenderAgent)")]
    public float reassignmentInterval = 0.25f;
    public float reassignmentThreshold = 3f;
    public float stickyRadius = 3f;
    public List<DefenderAgent> defenderAgents = new List<DefenderAgent>();

    [Header("Episode Start")]
    [Tooltip("If true, attackers return to their ORIGINAL position/rotation at new episode start.")]
    public bool resetAttackersToOriginal = true;

    // --- caches ---
    private readonly Dictionary<Transform, (Vector3 pos, Quaternion rot)> _defenderSpawns =
        new Dictionary<Transform, (Vector3 pos, Quaternion rot)>();
    private readonly Dictionary<Transform, Vector3> _attackerLastPos =
        new Dictionary<Transform, Vector3>();
    private readonly Dictionary<Transform, (Vector3 pos, Quaternion rot)> _attackerSpawns =
        new Dictionary<Transform, (Vector3 pos, Quaternion rot)>(); // ORIGINAL attacker spawns

    // assignment state
    private readonly Dictionary<Transform, Transform> _assignment = new Dictionary<Transform, Transform>(); // defender->attacker
    private readonly Dictionary<Transform, float> _stickyUntil = new Dictionary<Transform, float>();    // defender->time
    private float _assignTimer = 0f;

    // -------- Unity lifecycle --------
    void OnValidate()
    {
        // auto-correct empty or swapped ranges
        if (Mathf.Approximately(xRange.x, xRange.y)) xRange = new Vector2(45f, 90f);
        if (Mathf.Approximately(zRange.x, zRange.y)) zRange = new Vector2(-45f, 50f);
        if (xRange.x > xRange.y) (xRange.x, xRange.y) = (xRange.y, xRange.x);
        if (zRange.x > zRange.y) (zRange.x, zRange.y) = (zRange.y, zRange.x);
        if (Mathf.Approximately(attackerY, 0f)) attackerY = 0.5f;
    }

    void Awake()
    {
        if (baseZone == null)
        {
            var go = GameObject.Find("BaseZone");
            if (go) baseZone = go.transform;
        }

        // cache defender spawns & ORIGINAL attacker spawns
        _defenderSpawns.Clear();
        foreach (var d in defenders) if (d) _defenderSpawns[d] = (d.position, d.rotation);

        _attackerSpawns.Clear();
        foreach (var a in attackers) if (a) _attackerSpawns[a] = (a.position, a.rotation);

        foreach (var a in attackers) if (a) _attackerLastPos[a] = a.position;

        RecomputeGreedyAssignment(true);
    }

    void Start()
    {
        ResetForNewEpisode();
    }

    void Update()
    {
        _assignTimer += Time.deltaTime;
        if (_assignTimer >= reassignmentInterval)
        {
            _assignTimer = 0f;
            RecomputeGreedyAssignment(false);
        }
    }

    // -------- Episode control --------
    /// <summary>
    /// Episode start:
    /// - Defenders return to initial spawns.
    /// - Attackers: if 'resetAttackersToOriginal' is true, go back to ORIGINAL spawn positions.
    ///             if false, keep their current positions.
    /// Zero out velocities for all rigidbodies.
    /// </summary>
    public void ResetForNewEpisode()
    {
        // Defenders
        foreach (var d in defenders)
        {
            if (!d) continue;
            if (_defenderSpawns.TryGetValue(d, out var S))
                d.SetPositionAndRotation(S.pos, S.rot);

            var rbD = d.GetComponent<Rigidbody>();
            if (rbD) { rbD.linearVelocity = Vector3.zero; rbD.angularVelocity = Vector3.zero; }
        }

        // Attackers
        foreach (var a in attackers)
        {
            if (!a) continue;
            var rbA = a.GetComponent<Rigidbody>();
            if (rbA) { rbA.linearVelocity = Vector3.zero; rbA.angularVelocity = Vector3.zero; }

            if (resetAttackersToOriginal && _attackerSpawns.TryGetValue(a, out var SA))
            {
                a.SetPositionAndRotation(SA.pos, SA.rot);
            }
            else if (baseZone != null)
            {
                a.rotation = YawLookAt(a.position, baseZone.position, attackerYawOffsetDeg, attackerYawJitterDeg);
            }

            _attackerLastPos[a] = a.position; // update anchor for minimum respawn distance
        }

        RecomputeGreedyAssignment(true);
    }

    /// <summary>Called when an attacker is intercepted → respawn into a random area.</summary>
    public void RespawnAttacker(Transform attacker)
    {
        if (!attacker) return;

        Vector3 oldPos = _attackerLastPos.TryGetValue(attacker, out var cached)
            ? cached : attacker.position;

        Vector3 newPos = FindValidSpawnPosition(attacker, oldPos,
            minRespawnDistanceFromOldPos,
            maxRespawnTries,
            minInterAttackerDistance,
            obstacleMask,
            obstacleSpawnCheckRadius
        );

        ApplyRespawn(attacker, newPos);
        _attackerLastPos[attacker] = newPos;

        RecomputeGreedyAssignment(false);
        // Debug.Log($"[Respawn] {attacker.name} -> {newPos}");
    }

    // -------- API used by DefenderAgent (kept for compatibility) --------
    public Vector3 GetNearestAttackerPosition(Vector3 fromPos, out float nearestDist)
    {
        nearestDist = float.MaxValue;
        Vector3 best = Vector3.zero;
        foreach (var t in attackers)
        {
            if (!t) continue;
            float d = Vector3.Distance(fromPos, t.position);
            if (d < nearestDist) { nearestDist = d; best = t.position; }
        }
        return best;
    }

    public Transform GetAssignedTarget(Transform defender)
    {
        if (defender != null && _assignment.TryGetValue(defender, out var a)) return a;
        return null;
    }

    public void ForceReassign(DefenderAgent who)
    {
        if (who == null) return;
        var d = who.transform;
        _stickyUntil[d] = 0f;
        if (_assignment.ContainsKey(d)) _assignment.Remove(d);
        RecomputeGreedyAssignment(false);
    }

    public void BroadcastTeamRewardAt(Vector3 hitPos, float amount, float radius, DefenderAgent except = null)
    {
        if (defenderAgents == null || defenderAgents.Count == 0) return;
        foreach (var ag in defenderAgents)
        {
            if (ag == null || ag == except) continue;
            float dist = Vector3.Distance(ag.transform.position, hitPos);
            if (dist <= radius && ag.HadRecentProgress(0.75f))
                ag.AddReward(amount);
        }
    }

    public void RecomputeGreedyAssignment(bool forceReassign)
    {
        var Ds = defenders.Where(d => d != null).ToList();
        var As = attackers.Where(a => a != null).ToList();
        if (Ds.Count == 0 || As.Count == 0) return;

        var now = Time.time;

        var pairs = new List<(Transform d, Transform a, float dist)>();
        foreach (var d in Ds)
            foreach (var a in As)
                pairs.Add((d, a, Vector3.Distance(d.position, a.position)));
        pairs.Sort((p, q) => p.dist.CompareTo(q.dist));

        var newAssign = new Dictionary<Transform, Transform>();
        var usedD = new HashSet<Transform>();
        var usedA = new HashSet<Transform>();

        foreach (var d in Ds)
        {
            // STICKY window & hysteresis
            if (!forceReassign && _assignment.TryGetValue(d, out var oldSticky) && oldSticky != null)
            {
                if (_stickyUntil.TryGetValue(d, out var t) && now < t)
                { newAssign[d] = oldSticky; usedD.Add(d); usedA.Add(oldSticky); continue; }

                float distOld = Vector3.Distance(d.position, oldSticky.position);
                if (distOld < stickyRadius)
                { newAssign[d] = oldSticky; usedD.Add(d); usedA.Add(oldSticky); _stickyUntil[d] = now + 0.8f; continue; }
            }

            foreach (var (dd, a, _) in pairs)
            {
                if (dd != d) continue;
                if (usedD.Contains(d) || usedA.Contains(a)) continue;

                if (!forceReassign && _assignment.TryGetValue(d, out var old) && old != null && old != a)
                {
                    float oldDist = Vector3.Distance(d.position, old.position);
                    float newDist = Vector3.Distance(d.position, a.position);
                    if (oldDist <= newDist + reassignmentThreshold)
                    {
                        if (!usedA.Contains(old))
                        { newAssign[d] = old; usedD.Add(d); usedA.Add(old); break; }
                    }
                }

                newAssign[d] = a; usedD.Add(d); usedA.Add(a); break;
            }
        }

        // Fallback if some defenders still have no target
        foreach (var d in Ds)
        {
            if (newAssign.ContainsKey(d)) continue;
            var nearest = As.Where(a => !usedA.Contains(a))
                            .OrderBy(a => Vector3.Distance(a.position, d.position))
                            .FirstOrDefault();
            if (nearest == null) nearest = As.OrderBy(a => Vector3.Distance(a.position, d.position)).FirstOrDefault();
            newAssign[d] = nearest;
        }

        _assignment.Clear();
        foreach (var kv in newAssign) _assignment[kv.Key] = kv.Value;
    }

    // -------- helpers --------

    private Vector3 FindValidSpawnPosition(
        Transform selfAttacker,
        Vector3 oldPos,
        float minDistFromOld,
        int maxTries,
        float minInterDist,
        LayerMask obsMask,
        float obsRadius)
    {
        int tries = 0;
        while (tries++ < maxTries)
        {
            Vector3 candidate = GetRandomSpawnPosition();

            // 1) far enough from old position
            if (Vector3.Distance(candidate, oldPos) < minDistFromOld) continue;

            // 2) not inside obstacles
            if (Physics.CheckSphere(candidate, obsRadius, obsMask, QueryTriggerInteraction.Ignore))
                continue;

            // 3) keep distance from other attackers
            Transform nearest = null;
            float nearestDist = float.MaxValue;
            foreach (var a in attackers)
            {
                if (a == null || a == selfAttacker) continue;
                float d = Vector3.Distance(candidate, a.position);
                if (d < nearestDist) { nearestDist = d; nearest = a; }
            }

            if (nearest != null && nearestDist < minInterDist)
            {
                Vector3 away = (candidate - nearest.position);
                if (away.sqrMagnitude < 1e-6f) away = (candidate - oldPos).sqrMagnitude > 0 ? (candidate - oldPos).normalized : Vector3.right;
                away = away.normalized * (minInterDist - nearestDist + spawnRepelNudge);

                Vector3 nudged = candidate + away;

                // clamp to spawn area
                nudged.x = Mathf.Clamp(nudged.x, xRange.x, xRange.y);
                nudged.z = Mathf.Clamp(nudged.z, zRange.x, zRange.y);
                nudged.y = attackerY;

                if (Physics.CheckSphere(nudged, obsRadius, obsMask, QueryTriggerInteraction.Ignore))
                    continue;

                bool tooClose = false;
                foreach (var a in attackers)
                {
                    if (a == null || a == selfAttacker) continue;
                    if (Vector3.Distance(nudged, a.position) < minInterDist) { tooClose = true; break; }
                }
                if (tooClose) continue;

                // Use OverlapSphere to avoid starting inside any collider at all
                var overlapsN = Physics.OverlapSphere(nudged, obsRadius, ~0, QueryTriggerInteraction.Ignore);
                bool anyOverlapN = false;
                foreach (var col in overlapsN)
                {
                    if (col == null) continue;
                    anyOverlapN = true; break;
                }
                if (anyOverlapN) continue;

                return nudged;
            }

            // 4) also ensure we don't overlap any collider (boats, props, etc.)
            var overlaps = Physics.OverlapSphere(candidate, obsRadius, ~0, QueryTriggerInteraction.Ignore);
            bool anyOverlap = false;
            foreach (var col in overlaps)
            {
                if (col == null) continue;
                anyOverlap = true; break;
            }
            if (anyOverlap) continue;

            return candidate;
        }

        // fallback attempts that still respect obstacle mask
        for (int i = 0; i < 10; i++)
        {
            Vector3 fallback = GetRandomSpawnPosition();
            if (!Physics.CheckSphere(fallback, obsRadius, obsMask, QueryTriggerInteraction.Ignore))
                return fallback;
        }
        return GetRandomSpawnPosition(); // worst case
    }

    private Vector3 GetRandomSpawnPosition(
)
    {
        float x = Random.Range(xRange.x, xRange.y);
        float z = Random.Range(zRange.x, zRange.y);
        return new Vector3(x, attackerY, z);
    }


    private void ApplyRespawn(Transform atk, Vector3 newWorldPos)
    {
        var rb = atk.GetComponent<Rigidbody>();
        if (rb) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; }

        Quaternion rot = baseZone != null
            ? YawLookAt(newWorldPos, baseZone.position, attackerYawOffsetDeg, attackerYawJitterDeg)
            : Quaternion.Euler(0f, attackerYawOffsetDeg, 0f);

        atk.SetPositionAndRotation(newWorldPos, rot);
    }


    private Quaternion YawLookAt(Vector3 from, Vector3 to, float yawOffsetDeg, float jitterDeg)
    {
        Vector3 dir = to - from; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-6f) return Quaternion.Euler(0f, yawOffsetDeg, 0f);
        var q = Quaternion.LookRotation(dir.normalized, Vector3.up);
        float jitter = jitterDeg > 0f ? Random.Range(-jitterDeg, jitterDeg) : 0f;
        return q * Quaternion.Euler(0f, yawOffsetDeg + jitter, 0f);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.yellow;
        var center = new Vector3((xRange.x + xRange.y) * 0.5f, attackerY, (zRange.x + zRange.y) * 0.5f);
        var size = new Vector3((xRange.y - xRange.x), 0.1f, (zRange.y - zRange.x));
        Gizmos.DrawWireCube(center, size);
    }

    // -------- utilities (Context Menu) --------
    [ContextMenu("Capture Current Attacker Positions as ORIGINAL")]
    private void CaptureCurrentAttackerSpawns()
    {
        _attackerSpawns.Clear();
        foreach (var a in attackers) if (a) _attackerSpawns[a] = (a.position, a.rotation);
        Debug.Log("[EpisodeManager] Captured current attacker positions as ORIGINAL.");
    }

    [ContextMenu("TEST: Respawn All Attackers Now")]
    private void TestRespawnAll()
    {
        foreach (var a in attackers) if (a) RespawnAttacker(a);
    }
}
