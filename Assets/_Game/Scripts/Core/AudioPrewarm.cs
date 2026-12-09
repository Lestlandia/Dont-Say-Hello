using System.Collections.Generic;
using UnityEngine;

namespace DontSayHello
{
    /// Loads (decompresses) audio clips at scene start, so the first stinger / footstep / breath doesn't stall the
    /// game for a moment when it first plays (clips imported without "Preload Audio Data" load on first use).
    public static class AudioPrewarm
    {
        public static void Load(IEnumerable<AudioClip> clips)
        {
            if (clips == null) return;
            foreach (var c in clips) Load(c);
        }

        public static void Load(AudioClip c)
        {
            if (c == null || c.loadType == AudioClipLoadType.Streaming) return;
            if (c.loadState == AudioDataLoadState.Unloaded) c.LoadAudioData();
        }
    }
}
