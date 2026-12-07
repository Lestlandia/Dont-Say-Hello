using UnityEngine;

namespace DontSayHello
{
    /// Tiny helper so inactive objects can be re-enabled later.
    public class Respawner : MonoBehaviour
    {
        static Respawner instance;

        public static void Schedule(GameObject go, float delay)
        {
            if (instance == null) instance = new GameObject("[Respawner]").AddComponent<Respawner>();
            instance.StartCoroutine(instance.Run(go, delay));
        }

        System.Collections.IEnumerator Run(GameObject go, float delay)
        {
            yield return new WaitForSeconds(delay);
            if (go != null) go.SetActive(true);
        }
    }
}
