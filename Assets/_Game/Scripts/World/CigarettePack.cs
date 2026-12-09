using UnityEngine;

namespace DontSayHello
{
    /// Interactable pack that refills cigarettes. Respawns after a delay so it can be tested repeatedly.
    /// Put on any object with a collider (e.g. a small cube).
    public class CigarettePack : MonoBehaviour, IInteractable
    {
        [Tooltip("Cigarettes given.")]
        public int amount = 3;
        [Tooltip("Seconds until it reappears (0 = never). Handy for testing.")]
        public float respawnSeconds = 5f;

        public string Prompt => $"{Controls.Tag(Controls.Act.Interact)} Take cigarettes (+{amount})";

        public void Interact(GameObject player)
        {
            var s = player.GetComponent<Smoking>();
            if (s == null) return;
            s.AddCigarettes(amount);
            HUD.ShowMessage($"+{amount} cigarettes", 1.5f);
            gameObject.SetActive(false);
            if (respawnSeconds > 0f) Respawner.Schedule(gameObject, respawnSeconds);
        }
    }
}
