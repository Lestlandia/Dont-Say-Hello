namespace DontSayHello
{
    /// Older name for an alley-mouth StalkerSpawnPoint, kept so existing scenes keep working.
    /// New maps can use StalkerSpawnPoint directly.
    public class AlleySpawnPoint : StalkerSpawnPoint
    {
        void Reset() { kind = SpawnKind.AlleyMouth; depth = 10f; }
    }
}
