using UnityEngine;

namespace DontSayHello
{
    /// The real corner: he stands Frozen at this point (looking into the street). The first sighting is silent.
    /// Once you've seen him, looked away (for `lookAwayTime`) and look at him AGAIN, he chases you at once, at any distance.
    /// If you walk further than `releaseDistance` without looking back, he starts following you unseen meanwhile.
    /// The StalkerDirector is suspended while this encounter is running. The console command "reset" resets it.
    /// Put it on an empty GameObject where he should stand.
    public class ScriptedEncounter : MonoBehaviour
    {
        public static bool AnyActive => activeCount > 0;
        static int activeCount;

        [Tooltip("The stalker. Empty = StalkerAI.Instance.")]
        public StalkerAI stalker;
        [Tooltip("Start the encounter when the scene starts.")]
        public bool startOnPlay = true;
        [Tooltip("You must have seen him before he can follow you.")]
        public bool requireSighting = true;
        [Tooltip("He starts following once you're this far from his corner (and not looking at him).")]
        public float releaseDistance = 16f;
        [Tooltip("Looking at him again after the first sighting starts the chase immediately (any distance).")]
        public bool chaseOnSecondLook = true;
        [Tooltip("You must have looked away this long (s) before the next look counts, so the first glance doesn't trigger it.")]
        public float lookAwayTime = 0.5f;

        public bool Running { get; private set; }
        public bool Released { get; private set; }
        bool seen; float awayTimer;

        void Start()
        {
            if (stalker == null) stalker = StalkerAI.Instance;
            if (startOnPlay) Begin();
        }

        void OnDisable() { SetRunning(false); }

        public void Begin()
        {
            if (stalker == null) return;
            stalker.Despawn();
            stalker.BeginFrozen(transform.position, EncounterType.Scripted);
            seen = false; Released = false; awayTimer = 0f;
            SetRunning(true);
            HUD.Log("Scripted encounter: he's on the corner");
        }

        public void ResetEncounter()
        {
            HUD.ShowMessage("Scripted encounter reset", 1f);
            Begin();
        }

        void SetRunning(bool on)
        {
            if (on == Running) return;
            Running = on;
            activeCount += on ? 1 : -1;
        }

        void Update()
        {
            if (!Running || stalker == null) return;
            if (stalker.Encounter != EncounterType.Scripted || !stalker.Active) { SetRunning(false); return; }

            var p = PlayerController.Instance;
            if (p == null) return;
            if (chaseOnSecondLook && seen && (stalker.State == StalkerState.Frozen || stalker.State == StalkerState.FollowUnseen))
            {
                if (!stalker.IsSeen) awayTimer += Time.deltaTime;
                else if (awayTimer >= lookAwayTime)
                {
                    HUD.Log("Scripted encounter: you looked again, CHASE");
                    stalker.ForceChase();   // plays the chase stinger
                    SetRunning(false);
                    return;
                }
                else awayTimer = 0f;
            }
            if (stalker.IsSeen) seen = true;

            if (!Released && stalker.State == StalkerState.Frozen && (seen || !requireSighting) && !stalker.IsSeen
                && Vector3.Distance(p.transform.position, transform.position) > releaseDistance)
            {
                Released = true;
                stalker.StartFollowing();
                HUD.Log("Scripted encounter: he's following");
            }
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0f, 0f, 0f, 0.8f);
            Gizmos.DrawWireCube(transform.position + Vector3.up, new Vector3(0.6f, 2f, 0.6f));
            Gizmos.color = new Color(1f, 0.2f, 0.2f, 0.25f);
            Gizmos.DrawWireSphere(transform.position, releaseDistance);
        }
    }
}
