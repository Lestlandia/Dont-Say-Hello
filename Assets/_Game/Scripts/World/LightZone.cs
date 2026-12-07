using UnityEngine;

namespace DontSayHello
{
    /// Lamp light pool: slowly raises sanity while the player stands inside.
    /// Add a trigger collider (e.g. a SphereCollider under a streetlamp) and this component.
    [AddComponentMenu("Don't Say Hello/Light Zone")]
    public class LightZone : SanityZone
    {
        protected override void Reset()
        {
            base.Reset();
            ratePerSecond = 1.5f;
        }
    }
}
