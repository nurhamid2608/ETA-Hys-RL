// English-commented version generated 2025-10-15 11:44
// Original author comments localized to English. Functional code unchanged.
// If you prefer bilingual comments, you can keep both languages side-by-side.

using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

public class DefenderAgent : Agent
{
    [Header("Refs")]
    public EpisodeManager episodeManager;   // drag from the scene (required)
    public Transform baseZone;              // optional

    [Header("Motion")]
    public float moveSpeed = 1.5f;
    public float turnSpeed = 160f;
    public int maxStepOverride = 7000;

    [Header("Obstacle Avoidance")]
    [Tooltip("Layer for obstacles. Create an 'Obstacle' layer and assign it to all obstacle objects.")]
    public LayerMask obstacleMask;
    [Tooltip("Max ray distance for obstacle sensors (m).")]
    public float rayDistance = 8f;
    [Tooltip("Ray angles (degrees) relative to the forward direction.")]
    public float[] rayAngles = new float[] { -45f, -22.5f, 0f, 22.5f, 45f };
    [Tooltip("Overlap check radius in front of the agent to shape avoidance.")]
    public float obstacleAvoidRadius = 2.0f;
    [Tooltip("Penalty when colliding with an obstacle.")]
    public float obstacleHitPenalty = 0.6f;

    // telemetry
    private Rigidbody rb;
    private int trueStepCount = 0;
    private int interceptCount = 0;

    public int CurrentEpisode { get; private set; }
    public int InterceptCount => interceptCount;
    public string LastEpisodeEndReason { get; private set; } = "N/A";

    // progress helpers
    private float prevAssignedDist = -1f;

    // stuck/progress tracking
    private int noProgressSteps = 0;
    private float lastProgressTime = -999f;
    public bool HadRecentProgress(float sec) => Time.time - lastProgressTime <= sec;

    public override void Initialize()
    {
        rb = GetComponent<Rigidbody>();
        MaxStep = 0;

        if (episodeManager == null)
            episodeManager = GetComponentInParent<EpisodeManager>();

        // optional auto-find base
        if (transform.parent != null && baseZone == null)
        {
            var foundBase = transform.parent.Find("BaseZone");
            if (foundBase != null) baseZone = foundBase;
        }
    }

    public override void OnEpisodeBegin()
    {
        CurrentEpisode++;
        interceptCount = 0;
        trueStepCount = 0;
        LastEpisodeEndReason = "New";
        prevAssignedDist = -1f;
        noProgressSteps = 0;
        lastProgressTime = Time.time;

        if (episodeManager != null)
            episodeManager.ResetForNewEpisode();
        else if (rb)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
    }

    public override void CollectObservations(VectorSensor sensor)
    {
        // self
        sensor.AddObservation(transform.localPosition); // 3
        sensor.AddObservation(transform.forward);       // 3

        // base (optional)
        if (baseZone != null) sensor.AddObservation(baseZone.localPosition); else sensor.AddObservation(Vector3.zero); // 3

        // nearest attacker (optional referensi)
        if (episodeManager != null)
        {
            float dNear;
            Vector3 nearPos = episodeManager.GetNearestAttackerPosition(transform.position, out dNear);
            sensor.AddObservation(transform.InverseTransformPoint(nearPos)); // 3
        }
        else sensor.AddObservation(Vector3.zero);

        // assigned attacker (core coordination)
        Vector3 assignedLocal = Vector3.zero;
        if (episodeManager != null)
        {
            var assigned = episodeManager.GetAssignedTarget(transform);
            if (assigned != null) assignedLocal = transform.InverseTransformPoint(assigned.position);
        }
        sensor.AddObservation(assignedLocal); // 3

        // --- Obstacle raycasts: (dist/range, hitFlag) per ray ---
        foreach (var ang in rayAngles)
        {
            Vector3 dir = Quaternion.Euler(0f, ang, 0f) * transform.forward;
            if (Physics.Raycast(transform.position, dir, out RaycastHit hit, rayDistance, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                sensor.AddObservation(hit.distance / rayDistance); // 0..1
                sensor.AddObservation(1f);                         // hit
            }
            else
            {
                sensor.AddObservation(1f); // far
                sensor.AddObservation(0f); // no-hit
            }
        }
        // total obs = 15 + 2*rayAngles.Length
    }

    public override void OnActionReceived(ActionBuffers actions)
    {
        trueStepCount++;
        if (trueStepCount >= maxStepOverride)
        {
            LastEpisodeEndReason = "MaxStep Timeout";
            EndEpisode();
            return;
        }

        int action = actions.DiscreteActions[0];

        if (action == 0)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            // discourage idling
            AddReward(-0.01f);
        }
        else
        {
            Vector3 moveDir = transform.forward;
            float turn = 0f;

            switch (action)
            {
                case 1: break;            // forward
                case 2: turn = 1; break;  // right
                case 3: turn = -1; break; // left
                case 4: moveDir = Vector3.zero; turn = 1; break;  // putar right
                case 5: moveDir = Vector3.zero; turn = -1; break; // putar left
            }

            transform.Rotate(Vector3.up, turn * turnSpeed * Time.deltaTime);
            rb.MovePosition(transform.position + moveDir * moveSpeed * Time.deltaTime);
        }

        // -------- Reward shaping toward target --------
        Transform assigned = episodeManager != null ? episodeManager.GetAssignedTarget(transform) : null;
        if (assigned != null)
        {
            float d = Vector3.Distance(transform.position, assigned.position);

            // small, steady progress
            if (prevAssignedDist >= 0f)
            {
                float delta = prevAssignedDist - d; // >0 makin dekat
                AddReward(Mathf.Clamp(delta, -0.5f, 0.5f) * 0.02f);

                if (delta > 0.005f) { noProgressSteps = 0; lastProgressTime = Time.time; }
                else noProgressSteps++;
            }
            prevAssignedDist = d;

            // commit-zone bonus (gentle)
            if (d < 2.5f) AddReward((2.5f - d) * 0.006f);
            if (d < 1.2f) AddReward((1.2f - d) * 0.012f);

            // stuck → force reassign (threshold 40 steps, penalty -0.15)
            if (noProgressSteps > 40)
            {
                AddReward(-0.15f);
                noProgressSteps = 0;
                episodeManager?.ForceReassign(this);
            }
        }
        else prevAssignedDist = -1f;

        // -------- Obstacle-avoidance shaping --------
        // (1) Ray-based penalti proporsional kedekatan halangan
        foreach (var ang in rayAngles)
        {
            Vector3 dir = Quaternion.Euler(0f, ang, 0f) * transform.forward;
            if (Physics.Raycast(transform.position, dir, out RaycastHit hit, rayDistance, obstacleMask, QueryTriggerInteraction.Ignore))
            {
                float frac = 1f - (hit.distance / rayDistance); // 0..1
                if (frac > 0f) AddReward(-0.003f * frac);
            }
        }
        // (2) Disk “nose” di depan agent
        Vector3 nose = transform.position + transform.forward * obstacleAvoidRadius * 0.5f;
        if (Physics.CheckSphere(nose, obstacleAvoidRadius, obstacleMask, QueryTriggerInteraction.Ignore))
            AddReward(-0.004f);

        // Gentle repulsion between defenders
        if (episodeManager != null && episodeManager.defenderAgents != null)
        {
            foreach (var mate in episodeManager.defenderAgents)
            {
                if (mate == null || mate == this) continue;
                float dd = Vector3.Distance(transform.position, mate.transform.position);
                if (dd < 5f) AddReward(-(5f - dd) * 0.0006f);
            }
        }

        // softer step penalty
        AddReward(-0.00015f);
    }

    private void OnCollisionEnter(Collision collision)
    {
        if (collision.transform.CompareTag("Attacker"))
        {
            // increased capture reward
            float indiv = 6.0f; // base
            if (episodeManager != null && episodeManager.GetAssignedTarget(transform) == collision.transform)
                indiv += 1.5f;  // bonus if this was the assigned target

            AddReward(indiv);

            // directional team reward: only agents nearby that made recent progress
            episodeManager?.BroadcastTeamRewardAt(transform.position, 0.3f, 6f, this);

            interceptCount++;
            LastEpisodeEndReason = "Intercept";

            episodeManager?.RespawnAttacker(collision.transform);

            prevAssignedDist = -1f;
            noProgressSteps = 0;
            lastProgressTime = Time.time;
            return;
        }

        if (collision.transform.CompareTag("BaseZone")) AddReward(-0.2f);
        else if (collision.transform.CompareTag("Wall")) { AddReward(-0.4f); LastEpisodeEndReason = "Hit Wall"; }
        else if (collision.transform.CompareTag("Obstacle")) { AddReward(-obstacleHitPenalty); LastEpisodeEndReason = "Hit Obstacle"; }
    }

    public override void Heuristic(in ActionBuffers actionsOut)
    {
        var actions = actionsOut.DiscreteActions;
        actions[0] = 0;

        if (Input.GetKey(KeyCode.W))
        {
            if (Input.GetKey(KeyCode.A)) actions[0] = 3;
            else if (Input.GetKey(KeyCode.D)) actions[0] = 2;
            else actions[0] = 1;
        }
        else if (Input.GetKey(KeyCode.A)) actions[0] = 5;
        else if (Input.GetKey(KeyCode.D)) actions[0] = 4;

        if (actions[0] == 0)
        {
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
        }
    }
}
