using UnityEngine;

namespace DontSayHello
{
    public enum SpawnKind { AlleyMouth, Doorway, Corner }

    /// A place where the StalkerDirector may put him. Drop it into any map.
    /// Place it on the ground where he stands, with the blue Z arrow pointing to where he would step OUT (the street).
    ///   Alley Mouth - mouth of an alley; Deep = further into the alley.        Glimpse, Deeper, Emerge
    ///   Doorway     - in a dark recessed doorway; Deep = back in the recess.     Glimpse, Emerge
    ///   Corner      - just behind a building corner; Deep = further back along the wall. Glimpse, Emerge
    public class StalkerSpawnPoint : MonoBehaviour
    {
        public SpawnKind kind = SpawnKind.AlleyMouth;
        [Tooltip("How far back (against the blue arrow) his 'deep' spot is (m). Alley ~10-13, doorway ~0.4, corner ~3.")]
        public float depth = 10f;
        [Tooltip("Mouth of a cluttered dead-end stalker alley: the only kind of point Step Out uses.")]
        public bool stalkerAlley;
        [Tooltip("Optional: where a 'Crossing' encounter walks him to (legacy director only).")]
        public StalkerSpawnPoint crossTo;
        [Tooltip("Allow this point to be used by the director.")]
        public bool active = true;
        [Tooltip("Only roll / spawn while you can't see this spot (recommended).")]
        public bool requireOutOfView = true;

        public Vector3 Mouth => transform.position;
        public Vector3 Deep => transform.position - transform.forward * depth;
        /// A step out onto the sidewalk/street.
        public Vector3 StepOut => transform.position + transform.forward * 2.5f;

        public bool Allows(EncounterType t)
        {
            switch (t)
            {
                // GLIMPSE disabled (Alexander, Dec 10): case EncounterType.Glimpse:
                case EncounterType.Emerge: return true;
                case EncounterType.Deeper: return kind == SpawnKind.AlleyMouth;
                case EncounterType.Crossing: return crossTo != null;
                case EncounterType.Behind: return false;
                default: return false;
            }
        }

        public EncounterType RandomType()
        {
            // GLIMPSE disabled (Alexander, Dec 10): was 1/3 Glimpse, 1/3 Deeper, 1/3 Emerge at alleys and 1/2 Glimpse, 1/2 Emerge elsewhere
            // if (kind == SpawnKind.AlleyMouth)
            //     switch (Random.Range(0, 3)) { case 0: return EncounterType.Glimpse; case 1: return EncounterType.Deeper; default: return EncounterType.Emerge; }
            // return Random.value < 0.5f ? EncounterType.Glimpse : EncounterType.Emerge;
            if (kind == SpawnKind.AlleyMouth) return Random.value < 0.5f ? EncounterType.Deeper : EncounterType.Emerge;
            return EncounterType.Emerge;
        }

        /// GLIMPSE disabled (Alexander, Dec 10): the share of point encounters that is left without Glimpse. The director scales the
        /// point weight by it, so Glimpse's old share goes proportionally to every remaining type.
        public float NonGlimpseShare => kind == SpawnKind.AlleyMouth ? 2f / 3f : 0.5f;

        public Color KindColor => kind == SpawnKind.AlleyMouth ? new Color(0.6f, 0f, 0.8f) : kind == SpawnKind.Doorway ? new Color(1f, 0.6f, 0f) : new Color(0f, 0.7f, 1f);

        void OnDrawGizmos()
        {
            var c = active ? KindColor : Color.grey; c.a = 0.8f;
            Gizmos.color = c;
            Gizmos.DrawWireCube(Mouth + Vector3.up, new Vector3(0.6f, 2f, 0.6f));
            Gizmos.DrawLine(Mouth + Vector3.up * 0.1f, Deep + Vector3.up * 0.1f);
            Gizmos.DrawLine(Mouth + Vector3.up, StepOut + Vector3.up);
            if (crossTo != null) { c.a = 0.3f; Gizmos.color = c; Gizmos.DrawLine(Mouth, crossTo.Mouth); }
        }
    }
}
