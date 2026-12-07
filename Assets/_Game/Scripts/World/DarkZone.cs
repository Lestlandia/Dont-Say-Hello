using UnityEngine;

namespace DontSayHello
{
    /// Darkness: slowly lowers sanity while the player stands inside.
    /// Add a trigger collider covering the dark area and this component.
    [AddComponentMenu("Don't Say Hello/Dark Zone")]
    public class DarkZone : SanityZone
    {
        protected override void Reset()
        {
            base.Reset();
            ratePerSecond = -1f;
        }
    }
}
