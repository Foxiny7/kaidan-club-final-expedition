using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // One voice coming out of one place (VoiceChat): a talker's mouth, or the walkie-talkie in someone's bag. The
    // AudioSource plays a clip of nothing but 1.0 so that Unity places it in 3D; OnAudioFilterRead multiplies that by the
    // decoded voice, so the voice gets the source's direction and distance. A short buffer (120 ms before it starts)
    // rides out the network's unevenness; a long one is cut back so that the delay never grows.
    // Filters after this component, in order: the radio's high-pass (radio only), the low-pass that is the walls' muffle
    // and the radio's top, then the radio's grit (radio only).
    internal sealed class VoiceStream : MonoBehaviour
    {
        private const int Rate = VoiceCodec.SampleRate;
        private const int StartFrames = 3, MostFrames = 10;
        private const float RadioTop = 3200f;

        private static AudioClip ones;

        private readonly object gate = new object();
        private readonly float[] ring = new float[Rate];
        private int head, count;
        private bool playing;
        private double phase;
        private float step = Rate / 48000f;
        private ulong lastSpeaker = ulong.MaxValue;
        private ushort lastSequence;

        private AudioSource source;
        private AudioLowPassFilter walls;
        private AudioSource squelch;

        internal NetworkPlayer Pawn { get; private set; }
        // The room's lobby: no pawn, no place; heard the same everywhere (VoiceChat).
        internal bool Flat { get; private set; }
        internal bool Radio { get; private set; }
        // Time.unscaledTime of the last frame that came, and whether a call is going on (radio: for the squelch).
        internal float HeardAt { get; private set; } = -10f;
        internal bool InCall { get; set; }
        // The teammate column (NetworkPlayer.Teammates.cs): who was heard last on it, and how loud (VoiceCodec.Level).
        internal ulong Speaker => lastSpeaker;
        internal float Level { get; private set; }

        // A lobby voice: under `parent`, flat (no 3D), no walls.
        internal static VoiceStream CreateFlat(Transform parent)
        {
            var root = new GameObject("LobbyVoice");
            root.transform.SetParent(parent, false);
            var source = root.AddComponent<AudioSource>();
            source.clip = Ones();
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.priority = 32;
            var stream = root.AddComponent<VoiceStream>();
            stream.Flat = true;
            stream.source = source;
            stream.step = Rate / (float)Mathf.Max(8000, AudioSettings.outputSampleRate);
            stream.walls = root.AddComponent<AudioLowPassFilter>();
            stream.walls.cutoffFrequency = 22000f;
            source.Play();
            return stream;
        }

        private static AudioClip Ones()
        {
            if (!ones)
            {
                ones = AudioClip.Create("VoiceOnes", Rate, 1, Rate, false);
                var data = new float[Rate];
                for (int i = 0; i < data.Length; i++) data[i] = 1f;
                ones.SetData(data, 0);
            }
            return ones;
        }

        internal static VoiceStream Create(NetworkPlayer pawn, bool radio, AudioClip squelchClip)
        {
            Ones();
            var root = new GameObject(radio ? "RadioVoice" : "Voice");
            root.transform.SetParent(pawn.transform, false);
            var source = root.AddComponent<AudioSource>();
            source.clip = ones;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 1f;
            source.dopplerLevel = 0f;
            source.priority = 32;
            var stream = root.AddComponent<VoiceStream>();
            stream.Pawn = pawn;
            stream.Radio = radio;
            stream.source = source;
            stream.step = Rate / (float)Mathf.Max(8000, AudioSettings.outputSampleRate);
            // One low-pass to an object (Unity allows no second): it is the walls' muffle, and on the radio also the top
            // of its narrow band (Set keeps it at or under RadioTop).
            if (radio) root.AddComponent<AudioHighPassFilter>().cutoffFrequency = 500f;
            stream.walls = root.AddComponent<AudioLowPassFilter>();
            stream.walls.cutoffFrequency = radio ? RadioTop : 22000f;
            // A small speaker in a bag: narrow, a little broken up 【占位】.
            if (radio) root.AddComponent<AudioDistortionFilter>().distortionLevel = .45f;
            if (radio && squelchClip)
            {
                var tail = new GameObject("Squelch");
                tail.transform.SetParent(root.transform, false);
                stream.squelch = tail.AddComponent<AudioSource>();
                stream.squelch.playOnAwake = false;
                stream.squelch.spatialBlend = 1f;
                stream.squelch.rolloffMode = AudioRolloffMode.Linear;
                stream.squelch.minDistance = 1f;
                stream.squelch.dopplerLevel = 0f;
                stream.squelch.clip = squelchClip;
            }
            source.Play();
            return stream;
        }

        // VoiceChat, every frame: how loud (the voice volume and the walls together), how muffled, how far it carries.
        internal void Set(float volume, float cutoff, float range)
        {
            source.volume = volume;
            source.maxDistance = range;
            walls.cutoffFrequency = Radio ? Mathf.Min(RadioTop, cutoff) : cutoff;
            if (squelch)
            {
                squelch.volume = volume * .6f;
                squelch.maxDistance = range;
            }
        }

        // The release on the far end: a click and a little hiss (rework 7.4).
        internal void Squelch()
        {
            if (squelch && squelch.clip) squelch.Play();
        }

        // A decoded frame. Frames from the same talker that come late, after a newer one, are dropped.
        internal void Push(ulong speaker, ushort sequence, float[] frame)
        {
            if (speaker == lastSpeaker && (short)(sequence - lastSequence) <= 0 && Time.unscaledTime - HeardAt < 1f) return;
            lastSpeaker = speaker;
            lastSequence = sequence;
            HeardAt = Time.unscaledTime;
            InCall = true;
            Level = VoiceCodec.Level(frame, 0, frame.Length);
            lock (gate)
            {
                // Too far behind: drop the oldest, keep the start-up margin.
                int most = MostFrames * VoiceCodec.FrameSamples;
                if (count + frame.Length > most)
                {
                    int drop = count + frame.Length - StartFrames * VoiceCodec.FrameSamples;
                    drop = Mathf.Clamp(drop, 0, count);
                    head = (head + drop) % ring.Length;
                    count -= drop;
                }
                int write = (head + count) % ring.Length;
                for (int i = 0; i < frame.Length; i++)
                {
                    ring[write] = frame[i];
                    if (++write == ring.Length) write = 0;
                }
                count += frame.Length;
            }
        }

        private void OnAudioFilterRead(float[] data, int channels)
        {
            lock (gate)
            {
                if (!playing && count >= StartFrames * VoiceCodec.FrameSamples) playing = true;
                for (int at = 0; at < data.Length; at += channels)
                {
                    float sample = 0f;
                    if (playing)
                    {
                        if (count < 2)
                        {
                            playing = false;
                            phase = 0;
                        }
                        else
                        {
                            float a = ring[head], b = ring[(head + 1) % ring.Length];
                            sample = a + (b - a) * (float)phase;
                            phase += step;
                            while (phase >= 1.0 && count > 1)
                            {
                                phase -= 1.0;
                                head = (head + 1) % ring.Length;
                                count--;
                            }
                        }
                    }
                    for (int c = 0; c < channels; c++) data[at + c] *= sample;
                }
            }
        }
    }
}
