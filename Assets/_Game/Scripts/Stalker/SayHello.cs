using System.Collections;
using UnityEngine;

namespace DontSayHello
{
    /// The first corner: walk up to him while he stands there and press E ("Say hello").
    /// You: "Hello?" ... him: "...". He does not react or move; the encounter carries on as designed. Once per encounter.
    /// Added automatically by ScriptedEncounter (settings are on the ScriptedEncounter).
    [RequireComponent(typeof(ScriptedEncounter))]
    public class SayHello : MonoBehaviour, IProximityInteractable
    {
        public const string PlayerLine = "Hello?", StalkerLine = "...";
        public const float PlayerLineTime = 1.5f, StalkerLineTime = 2f;

        ScriptedEncounter enc;
        bool used;

        public string Prompt => $"{Controls.Tag(Controls.Act.Interact)} Say hello";
        public float Reach => enc != null ? enc.helloReach : 3f;
        public Vector3 Point => enc != null && enc.stalker != null ? enc.stalker.transform.position + Vector3.up * 1.4f : transform.position;
        public bool Available => !used && enc != null && enc.allowHello && enc.Running && enc.stalker != null
                                 && enc.stalker.State == StalkerState.Frozen && !Subtitles.Busy;

        void Awake() => enc = GetComponent<ScriptedEncounter>();
        void OnEnable() => Interactor.Proximity.Add(this);
        void OnDisable() => Interactor.Proximity.Remove(this);

        public void ResetHello() => used = false;

        public void Interact(GameObject player)
        {
            if (!Available) return;
            used = true;
            HUD.Log("Said hello. He didn't answer.");
            StartCoroutine(Lines(player != null ? player.GetComponent<Sanity>() : null));
        }

        IEnumerator Lines(Sanity sanity)
        {
            yield return Play();
            if (sanity != null && enc.helloSanityLoss > 0f) sanity.Add(-enc.helloSanityLoss);
        }

        /// The two subtitle lines (also the console command "hello"). Wait on it for the end.
        public static Coroutine Play()
        {
            Subtitles.Say(PlayerLine, PlayerLineTime);
            Subtitles.Say(StalkerLine, StalkerLineTime, Subtitles.Dim);
            return Subtitles.Instance.StartCoroutine(Subtitles.WaitUntilDone());
        }
    }
}
