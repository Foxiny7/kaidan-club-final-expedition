using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Her hunt's music (asked for 2026-12-03, after the music L4D2 plays when a special infected has you): a 30 s cue,
    // Resources/Music/HuntChase (ElevenLabs; Tools~/music_hunt.py), that only a living explorer hears, and only once they
    // have seen her: she is out of her container, on their screen within SightRange, and a ray from their eye reaches
    // her. It plays from its opening hit; it fades out when they have not seen her for LoseAfter, when she is back in a
    // container or beaten down, when the match is over, or when they are no longer in it (taken, killed, out through the
    // gate). Once it has played it starts again only after she has been out of their sight for LoseAfter, or in her
    // next hunt, so one chase does not hear the opening hit twice.
    // Her own sounds stay on top (不要盖过箱女本身的声音): the take has little in her voice's band and a dip there besides
    // (music_hunt.py), it plays well under her (Level), and while one of her sounds is heard it is pressed down further,
    // by how loud that sound is where the listener is. Her steps do not count: they come too often.
    // Every screen works this out alone and nothing is sent: while she is out every screen knows where she is anyway
    // (HuntView). Not on her own screen, not for the dead. How loud: Level times the music volume (GameSettings).
    internal sealed class HuntMusic : MonoBehaviour
    {
        private const string Resource = "Music/HuntChase";
        private const float Level = .55f;       // 【建议】 at 100 % music volume (the file sits at -20 LUFS)
        private const float SightRange = 20f;   // 【建议】 m
        private const float LoseAfter = 8f;     // 【建议】 s without seeing her
        private const float LoseFade = 2.5f, StopFade = 1.5f;
        private const float Duck = .4f;         // 【建议】 under her sounds heard at full: 40 % (-8 dB)
        private const float DuckAttack = .06f, DuckRelease = .7f;
        private const float CheckEvery = .1f;
        private const float BodyReach = .45f;   // a ray stopped this close to the point on her has reached her
        // Where on her the rays go: upright, and crouched or on all fours.
        private static readonly float[] Upright = { .4f, .95f, 1.5f }, Low = { .3f, .6f };
        // Her own sounds (HuntView, Foley/): what she does and her voice.
        private static readonly string[] HerSounds =
        {
            "Hunt_Emerge", "Hunt_Whiff", "Hunt_Miss", "Hunt_Knockback", "Hunt_Hit", "Hunt_Grab", "Hunt_Hold", "Hunt_NeckSnap",
            "Hunt_BodyFall", "Hunt_Death", "HiderShriek", "FinalHunt_Rage", "FinalHunt_Cry_A", "FinalHunt_Cry_B",
            "FinalHunt_Cry_C",
        };

        private static HuntMusic current;

        private readonly HashSet<AudioClip> herSounds = new HashSet<AudioClip>();
        private AudioSource source;
        private HuntView hunt;
        private LocalSession session;
        private float lookAt, checkAt, scanAt, seenAt = float.NegativeInfinity;
        private float fade, fadeSpeed, duck = 1f, heard;
        private bool playing, armed = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Create()
        {
            if (Application.isBatchMode || current) return;
            var holder = new GameObject("HuntMusic");
            DontDestroyOnLoad(holder);
            current = holder.AddComponent<HuntMusic>();
        }

        private void Awake()
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            source.priority = 0;
            source.dopplerLevel = 0f;
            source.bypassReverbZones = true;
            source.bypassListenerEffects = true;
            source.ignoreListenerPause = true;
            source.volume = 0f;
            source.clip = Resources.Load<AudioClip>(Resource);
            if (!source.clip) Debug.LogWarning("[HuntMusic] Resources/" + Resource + " is missing.");
            foreach (var name in HerSounds)
            {
                var clip = Resources.Load<AudioClip>("Foley/" + name);
                if (clip) herSounds.Add(clip);
            }
        }

        private void Update()
        {
            if (!source.clip) return;
            float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, .1f);
            bool about = Watching(out var pawn, out var view);
            bool sawNow = false;
            if (about && now >= checkAt)
            {
                checkAt = now + CheckEvery;
                if (Sees(pawn, view))
                {
                    seenAt = now;
                    sawNow = true;
                }
            }
            bool lost = now - seenAt >= LoseAfter;
            if (playing)
            {
                if (!about) FadeOut(StopFade, "she is not about, or this explorer is not in it any more");
                else if (lost) FadeOut(LoseFade, "lost sight of her");
                else if (!source.isPlaying) playing = false;   // played to its end
            }
            if (!playing && !armed && (!about || lost)) armed = true;
            if (!playing && armed && sawNow) Play(Vector3.Distance(view.transform.position, hunt.Position));

            fade = Mathf.MoveTowards(fade, playing && fadeSpeed <= 0f ? 1f : 0f, (fadeSpeed > 0f ? fadeSpeed : 1000f) * dt);
            if (playing && fadeSpeed > 0f && fade <= 0f)
            {
                source.Stop();
                playing = false;
            }
            if (playing && now >= scanAt)
            {
                scanAt = now + CheckEvery;
                heard = HerSoundHeard(view ? view.transform.position : transform.position);
            }
            else if (!playing) heard = 0f;
            float target = 1f - (1f - Duck) * heard;
            duck = Mathf.MoveTowards(duck, target, dt / (target < duck ? DuckAttack : DuckRelease));
            source.volume = Level * GameSettings.MusicVolume * fade * fade * duck;
        }

        // She is out and not beaten, the match goes on, and this screen is a living explorer's in the house.
        private bool Watching(out NetworkPlayer pawn, out Camera view)
        {
            pawn = null;
            view = null;
            var manager = NetworkManager.Singleton;
            if (!manager || !manager.IsListening || manager.LocalClient == null) return false;
            var mine = manager.LocalClient.PlayerObject;
            if (!mine || !mine.TryGetComponent(out pawn) || !pawn.AliveInside) return false;
            if (!hunt || !session)
            {
                if (Time.unscaledTime < lookAt) return false;
                lookAt = Time.unscaledTime + 1f;
                hunt = FindFirstObjectByType<HuntView>();
                session = FindFirstObjectByType<LocalSession>();
                if (!hunt || !session) return false;
            }
            if (!hunt.Out || hunt.Phase == HuntPhase.Dead || session.MatchOver) return false;
            view = pawn.EyeCamera ? pawn.EyeCamera : Camera.main;
            return view;
        }

        // On their screen, near enough, and a ray from their eye reaches one of the points on her.
        private bool Sees(NetworkPlayer pawn, Camera view)
        {
            if (pawn.HeldInTheOpen) return true;
            var eye = view.transform.position;
            var feet = hunt.Position;
            if ((feet - eye).sqrMagnitude > SightRange * SightRange) return false;
            var heights = hunt.Phase == HuntPhase.Emerging || hunt.Gait == HuntGait.AllFours ? Low : Upright;
            foreach (float height in heights)
            {
                var point = feet + Vector3.up * height;
                var onScreen = view.WorldToViewportPoint(point);
                if (onScreen.z <= 0f || onScreen.x < 0f || onScreen.x > 1f || onScreen.y < 0f || onScreen.y > 1f) continue;
                float distance = Vector3.Distance(eye, point);
                if (!Physics.Linecast(eye, point, out var hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) ||
                    hit.distance >= distance - BodyReach)
                    return true;
            }
            return false;
        }

        // The loudest of her sounds playing now, as heard at `listener` (0 to 1): its volume, and the fall with
        // distance its source is set up with.
        private float HerSoundHeard(Vector3 listener)
        {
            float loudest = 0f;
            foreach (var voice in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            {
                if (!voice.isPlaying || !voice.clip || !herSounds.Contains(voice.clip)) continue;
                float gain = voice.volume;
                if (voice.spatialBlend > 0f)
                {
                    float distance = Vector3.Distance(listener, voice.transform.position);
                    float near = Mathf.Max(voice.minDistance, .01f);
                    float roll = distance <= near ? 1f
                        : voice.rolloffMode == AudioRolloffMode.Linear
                            ? Mathf.Clamp01(1f - (distance - near) / Mathf.Max(voice.maxDistance - near, .01f))
                            : near / distance;
                    gain *= Mathf.Lerp(1f, roll, voice.spatialBlend);
                }
                loudest = Mathf.Max(loudest, gain);
            }
            return Mathf.Clamp01(loudest);
        }

        private void Play(float distance)
        {
            source.Stop();
            source.time = 0f;
            source.Play();
            playing = true;
            armed = false;
            fadeSpeed = 0f;
            fade = 1f;    // the opening hit lands at full
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log("[HuntMusic] starts: saw her " + distance.ToString("0.0") + " m away");
#endif
        }

        private void FadeOut(float seconds, string why)
        {
            if (fadeSpeed > 0f) return;
            fadeSpeed = 1f / seconds;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log("[HuntMusic] fades out at " + source.time.ToString("0.0") + " s: " + why);
#else
            _ = why;
#endif
        }

        private void OnDestroy()
        {
            if (current == this) current = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => current = null;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // For the shot tools' logs: whether it plays, where in the cue, how loud, and how far it is pressed down.
        internal static string Describe() => !current ? "none"
            : (current.playing ? "playing at " + current.source.time.ToString("0.0") + " s" : "quiet") +
              ", volume " + current.source.volume.ToString("0.000") + ", pressed to " + current.duck.ToString("0.00") +
              " under her sounds, armed " + current.armed;
#endif
    }
}
