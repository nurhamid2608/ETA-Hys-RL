// English-commented version generated 2025-10-15 11:44
// Original author comments localized to English. Functional code unchanged.
// If you prefer bilingual comments, you can keep both languages side-by-side.

using UnityEngine;

[RequireComponent(typeof(Collider))]
public class DefenderHitRelay : MonoBehaviour
{
    [Tooltip("Drag the EpisodeManager from the scene here")]
    public EpisodeManager episodeManager;

    [Tooltip("Layer(s) considered as 'Attacker'")]
    public LayerMask attackerLayers;

    // Use one of the two events below—match your collider setup.
    // If using physical collision (IsTrigger=false), use OnCollisionEnter.
    // If using a trigger volume (IsTrigger=true), use OnTriggerEnter.

    void OnCollisionEnter(Collision c)
    {
        if (((1 << c.gameObject.layer) & attackerLayers) == 0) return;
        if (episodeManager != null)
        {
            episodeManager.RespawnAttacker(c.transform);
        }
    }

    void OnTriggerEnter(Collider other)
    {
        if (((1 << other.gameObject.layer) & attackerLayers) == 0) return;
        if (episodeManager != null)
        {
            episodeManager.RespawnAttacker(other.transform);
        }
    }
}
