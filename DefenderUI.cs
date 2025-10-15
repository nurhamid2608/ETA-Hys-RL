// English-commented version generated 2025-10-15 11:44
// Original author comments localized to English. Functional code unchanged.
// If you prefer bilingual comments, you can keep both languages side-by-side.

using System.Linq;
using System.Text;
using UnityEngine;
using TMPro;

public class DefenderUI : MonoBehaviour
{
    [Header("UI")]
    public TextMeshProUGUI infoText;

    [Header("Agents")]
    [Tooltip("Leave empty to auto-find all DefenderAgents in the scene")]
    public DefenderAgent[] agents;

    [Header("Options")]
    public bool autoFindOnAwake = true;   // auto-discover agents on start
    public bool showPerAgentRows = false; // if true, also show each agent row

    void Awake()
    {
        if (autoFindOnAwake && (agents == null || agents.Length == 0))
        {
            agents = FindObjectsOfType<DefenderAgent>()
                     .OrderBy(a => a.name)
                     .ToArray();
        }
    }

    void Update()
    {
        if (infoText == null) return;
        if (agents == null || agents.Length == 0) { infoText.text = "No DefenderAgent found."; return; }

        // Mean cumulative reward (per-episode)
        float meanReward = agents.Average(a => a != null ? a.GetCumulativeReward() : 0f);
        int totalIntercepts = agents.Sum(a => a != null ? a.InterceptCount : 0);
        int maxStep = agents.Max(a => a != null ? a.StepCount : 0);
        int episode = agents.Max(a => a != null ? a.CurrentEpisode : 0);

        var sb = new StringBuilder();
        sb.AppendLine($"<b>Defenders:</b> {agents.Length}");
        sb.AppendLine($"<b>Episode:</b> {episode}");
        sb.AppendLine($"<b>Step (max of all):</b> {maxStep}");
        sb.AppendLine($"<b>Mean Reward:</b> {meanReward:F3}");
        sb.AppendLine($"<b>Total Intercepts (all):</b> {totalIntercepts}");

        if (showPerAgentRows)
        {
            sb.AppendLine();
            foreach (var a in agents)
            {
                if (a == null) continue;
                sb.AppendLine(
                    $"<b>{a.name}</b>  R={a.GetCumulativeReward():F3}  " +
                    $"Int={a.InterceptCount}  Step={a.StepCount}  Last={a.LastEpisodeEndReason}"
                );
            }
        }

        infoText.text = sb.ToString();
    }
}
