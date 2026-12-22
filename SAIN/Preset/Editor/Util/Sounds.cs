using SAIN.Helpers;
using Comfort.Common;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace SAIN.Editor;

internal class Sounds
{
    private static GUISounds GUISounds
    {
        get { return Singleton<GUISounds>.Instance; }
    }

    private static UISoundsWrapper _soundsWrapper;
    private static AudioSource _audioSource;

    private static void getWrapper()
    {
#if SPT5
        _soundsWrapper = GUISounds._UISounds;
        _audioSource = GUISounds._uiAudioSource;
#else
        _soundsWrapper = AccessTools.Field(typeof(GUISounds), "_UISounds").GetValue(GUISounds) as UISoundsWrapper;
        _audioSource = AccessTools.Field(typeof(GUISounds), "audioSource_0").GetValue(GUISounds) as AudioSource;
#endif
    }

    public static void PlaySound(EUISoundType soundType, float volume = 1f)
    {
        // The preset is loaded before the game has made its UI sounds.
        if (GUISounds == null)
        {
            return;
        }

        volume = Mathf.Clamp(volume, 0f, 1f);
        if (_soundsWrapper == null)
        {
            getWrapper();
        }
        if (SoundLimiter < Time.time)
        {
            SoundLimiter = Time.time + 0.05f;
            playSound(soundType, volume);
        }
    }

    private static void playSound(EUISoundType soundType, float volume)
    {
        if (_soundsWrapper == null || _audioSource == null)
        {
#if DEBUG
            Logger.LogWarning($"null");
#endif
            Singleton<GUISounds>.Instance.PlayUISound(soundType);
        }
        else
        {
            var clip = _soundsWrapper.GetUIClip(soundType);
            if (clip == null)
            {
                return;
            }
            _audioSource.PlayOneShot(clip, volume);
        }
#if DEBUG
        if (SAINPlugin.DebugMode)
        {
            Logger.LogDebug(soundType);
        }
#endif
    }

    private static float SoundLimiter;
}
