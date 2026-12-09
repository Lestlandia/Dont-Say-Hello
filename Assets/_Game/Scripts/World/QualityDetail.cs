using UnityEngine;

namespace DontSayHello
{
    /// Hides its children (small props: parked cars, bins, bollards...) on the Low quality preset.
    public class QualityDetail : MonoBehaviour
    {
        [Tooltip("Hidden at this quality and below.")]
        public GameQuality.Level hideAtOrBelow = GameQuality.Level.Low;
        float next;
        bool shown = true;

        void Update()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + 1f;
            bool show = GameQuality.Current > hideAtOrBelow;
            if (show == shown) return;
            shown = show;
            foreach (Transform t in transform) t.gameObject.SetActive(show);
        }
    }
}
