"""The hunt's sounds (rework 7.17, user 2026-12-02: "中途没有音效呀"), step 2 of 2: from the takes picked in the
ElevenLabs flow "猎杀音效（出箱、抓、处决、被打）" (which take and why: Import~/sfx_hunt/nodes.json) and the game's
own HiderShriek.wav to the files the game loads. Run sfx_hunt_decode.py (in Blender) first.

  python -I sfx_hunt.py <project root>

  python -I sfx_hunt.py <project root> --install     (also copies them into Assets/_Game/Resources/Foley/)

Reads  Assets/_Art/Import~/sfx_hunt/wav/<Name>_<n>.wav         (never written to)
       Assets/_Game/Resources/Foley/HiderShriek.wav            (never written to)
Writes Assets/_Art/Import~/sfx_hunt/out/Hunt_<Name>.wav        (WAV 48 kHz 16-bit mono, like the other Foley)
       Assets/_Art/Import~/sfx_hunt/Hunt_Preview.wav           (all of them in order, 0.6 s apart, to listen through)

HuntView plays each one the frame its moment comes, so each file is cut so that what matters lands where the
animation has it (seconds into the file, below). ElevenLabs refuses a little girl screaming (audio brief 8.2), so
her voice in Hunt_Hit, Hunt_Death and Hunt_Knockback is made from HiderShriek. Two things the user has said about
such voices: a scream that drops in pitch and goes muffled is dull and heavy (2026-11-28), and one pushed higher
than the source, shaken and brightened sounds like an insect, not a girl in pain (2026-12-02, about the first
versions of these three and the 2026-11-28 Hunt_Knockback). So: the pitch of the source or a little under it, no
shake, no added top, no hiss; her own lower octave under it for a body; close and dry. The noise comes from a
fixed seed.
"""
import os
import shutil
import sys

import numpy as np
from scipy import signal
from scipy.io import wavfile

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import sfx_derive as d  # noqa: E402  (the shared helpers: stretch, pitch, varispeed, filt, level, fade, place, finish)

SR = d.SR
ROOT = sys.argv[1] if len(sys.argv) > 1 else "."
TAKES = os.path.join(ROOT, "Assets", "_Art", "Import~", "sfx_hunt", "wav")
FOLEY = os.path.join(ROOT, "Assets", "_Game", "Resources", "Foley")
OUT = os.path.join(ROOT, "Assets", "_Art", "Import~", "sfx_hunt", "out")
RNG = np.random.default_rng(20261203)


def take(name, n):
    return d.load(os.path.join(TAKES, "%s_%d.wav" % (name, n)))


def front(x, at_db=-6.0):
    """The first 5 ms that come within `at_db` of the loudest 5 ms: where a hit lands."""
    w = int(.005 * SR)
    c = np.concatenate([[0.0], np.cumsum(x * x)])
    e = np.sqrt(np.maximum(c[w:] - c[:-w], 0.0) / w)
    return int(np.argmax(e >= e.max() * d.db(at_db)))


def onset(x, at_db=-40.0):
    return int(np.argmax(np.abs(x) >= np.max(np.abs(x)) * d.db(at_db)))


def cut(x, start, seconds, t_out):
    """`seconds` from sample `start` (silence first if `start` is negative), faded in over 3 ms and out."""
    if start < 0:
        x, start = np.concatenate([np.zeros(-start), x]), 0
    y = x[start:start + int(seconds * SR)]
    return d.fade(y, .003, min(t_out, len(y) / SR / 2))


def peak_to(x, peak_db=-1.0):
    return x * d.db(peak_db) / (np.max(np.abs(x)) + 1e-12)


def body(x, semis, cutoff, gain):
    """The weight a thin take lacks: itself an octave or so down, kept to its bottom."""
    return x + gain * d.filt(d.pitch(x, semis), "lowpass", cutoff, 4)


def emerge():
    """1.0 s. She drops out of the container onto the floor: hands at 0.02 s, the rest of her 0.3 s later.
    (The container's own Open_ sound is the lid.)"""
    x = take("Hunt_Emerge", 2)
    return peak_to(cut(x, onset(x) - int(.02 * SR), 1.0, .25))


def whiff():
    """0.45 s. Both hands shoot out and close on nothing: the swish peaks 0.1 s in, as the arms are out."""
    x = take("Hunt_Whiff", 2)
    return peak_to(cut(x, front(x) - int(.10 * SR), .45, .15), -3.0)


def miss():
    """0.7 s (2026-12-05, the pounce). A pounce that caught nobody: her hands and knees come down on the bare floor
    at 0.02 s, the weight of her a moment after, and a short skid of skin on wood. Played at the end of the pounce."""
    x = take("Hunt_Emerge", 3)
    hands = cut(x, onset(x) - int(.02 * SR), .45, .15)
    thump = take("Hunt_BodyFall", 4)
    thump = cut(thump, front(thump) - int(.01 * SR), .4, .2)
    skid = take("Hunt_Whiff", 4)
    skid = d.filt(cut(skid, front(skid) - int(.05 * SR), .35, .2), "lowpass", 1800.0)
    y = d.place(.7, [(0.0, hands, 1.0), (.06, d.filt(thump, "lowpass", 800.0), .55), (.12, skid, .25)])
    return peak_to(y, -2.0)


def grab():
    """1.0 s. Her hands on their head at 0.02 s; their knees on the floor at 0.35 s (HuntView.SettleSeconds)."""
    x = take("Hunt_Grab", 2)
    hands = cut(x, onset(x) - int(.02 * SR), .42, .12)
    knees = x[int(.80 * SR):]
    knees = body(cut(knees, front(knees) - int(.01 * SR), .5, .2), -12.0, 260.0, 1.6)
    thump = take("Hunt_BodyFall", 2)
    thump = cut(thump, front(thump) - int(.01 * SR), .45, .25)
    y = d.place(1.0, [(0.0, hands, 1.0), (.34, knees, .8), (.34, d.filt(thump, "lowpass", 900.0), .45)])
    return peak_to(y)


def hold():
    """5.6 s. The hold, from the grab to the moment before the neck goes (6 s after the grab): the strain winds up
    all the way and stops dead, without a tail, where Hunt_NeckSnap comes in."""
    x = take("Hunt_Hold", 3)
    x = d.level(x[onset(x):], .55, .25)
    y = x[:int(5.6 * SR)].copy()
    t = np.arange(len(y)) / SR
    y *= d.db(-14.0 + 14.0 * (t / 5.6) ** 1.3)          # 14 dB quieter at the start than at the end
    y = d.fade(y, .25, .03)
    return peak_to(y, -3.0)


def neck():
    """0.6 s. The crack at 0.02 s, the gristle after it, and under both the thud a neck has and the take lacks."""
    x = take("Hunt_NeckSnap", 1)
    x = cut(x, front(x) - int(.02 * SR), .6, .2)
    sharp = take("Hunt_NeckSnap", 2)
    sharp = cut(sharp, front(sharp) - int(.02 * SR), .3, .1)
    y = body(x, -14.0, 320.0, 1.3)
    y[:len(sharp)] += .7 * sharp
    return peak_to(y)


def body_fall():
    """1.4 s. The body tips from its knees: cloth first, the floor at 0.72 s (ExplorerCorpse.FallSeconds 0.75)."""
    x = take("Hunt_BodyFall", 1)
    return peak_to(cut(x, front(x) - int(.72 * SR), 1.45, .3))


def cry(src, start, length, factor, semis, drive, low):
    """Her voice out of the scream: `length` seconds of it from `start`, `factor` times as long, `semis` semitones
    under where she screams (never over), torn by `drive`, with `low` of her own lower octave under it."""
    part = src[int(start * SR):int((start + length) * SR)]
    y = d.stretch(part, factor) if abs(factor - 1.0) > .01 else part.copy()
    if semis:
        y = d.pitch(y, semis)
    y = y + low * d.filt(d.pitch(y, -12.0), "lowpass", 1100.0, 4)
    y = np.tanh(drive * y / (np.max(np.abs(y)) + 1e-9))
    return y / (np.max(np.abs(y)) + 1e-9)


def dry_room(x, seconds, decay):
    """What a small room gives back of it: short, and darker than the voice."""
    n = int(seconds * SR)
    ir = RNG.standard_normal(n) * np.exp(-np.arange(n) / (decay * SR))
    wet = d.filt(d.filt(signal.fftconvolve(x, ir), "highpass", 300.0), "lowpass", 5000.0)
    return wet / (np.max(np.abs(wet)) + 1e-9)


def hit(src):
    """0.9 s. A blow lands on her (the kill route): the thud at 0.02 s, and one short cry of pain knocked out of
    her: it starts where she screams and is over in a third of a second."""
    x = take("Hunt_Hit", 2)
    thud = cut(x, front(x) - int(.02 * SR), .4, .15)
    voice = cry(src, 0.0, .55, 1.0, -3.0, 2.2, .55)
    t = np.arange(len(voice)) / SR
    voice *= np.where(t < .16, 1.0, np.exp(-(t - .16) / .085))
    voice = d.fade(voice[:int(.5 * SR)], .004, .1)
    y = d.place(.9, [(0.0, peak_to(thud), 1.0), (.03, voice, .6), (.04, dry_room(voice, .25, .05), .1)])
    return peak_to(d.fade(y, 0.0, .2))


def knockback(src):
    """1.7 s. A talisman is stuck on her mid-hunt: the slap of the paper, and a cry of pain that starts at the top
    of her voice and falls away as she is thrown back (the fall is the source's own, squeezed into a second)."""
    voice = cry(src, 0.0, 2.0, .6, -2.0, 2.4, .5)                       # 1.2 s
    t = np.arange(len(voice)) / SR
    voice *= np.where(t < .55, 1.0, np.exp(-(t - .55) / .3))
    voice = d.fade(voice, .003, .25)
    m = int(.05 * SR)
    slap = d.filt(RNG.standard_normal(m), "highpass", 900.0) * np.exp(-np.arange(m) / (.006 * SR))
    slap /= np.max(np.abs(slap))
    y = d.place(1.7, [(0.0, slap, .7), (.012, voice, 1.0), (.03, dry_room(voice, .35, .07), .14)])
    return peak_to(d.fade(y, 0.0, .3))


def death(src):
    """3.0 s, from the frame HakoOnnaHunter.Die() starts (Hunt_Death: struck at 0.21 s, on her knees at 0.83 s, down
    on her side by 1.6 s). One scream, the whole of it and a little slower: full while she is struck, falling with
    her as the source itself falls, giving out as she goes down and gone where she meets the floor. The two falls
    are a small body's."""
    voice = cry(src, 0.0, 2.0, 1.1, -2.0, 2.8, .6)                      # 2.2 s
    t = np.arange(len(voice)) / SR
    voice *= np.where(t < .85, 1.0, d.db(-14.0 * np.clip((t - .85) / .75, 0.0, 1.0)))   # 14 dB down by the floor
    voice *= np.where(t < 1.6, 1.0, np.exp(-(t - 1.6) / .05))
    voice = voice[:int(1.9 * SR)]
    blow = take("Hunt_Hit", 2)
    blow = cut(blow, front(blow) - int(.01 * SR), .35, .15)
    knees = take("Hunt_Emerge", 4)
    knees = d.pitch(cut(knees, front(knees) - int(.01 * SR), .4, .2), 3.0)
    down = take("Hunt_BodyFall", 2)
    down = d.pitch(cut(down, front(down) - int(.02 * SR), .9, .4), 4.0)
    y = d.place(3.0, [(0.0, d.fade(voice, .003, .05), 1.0), (.015, dry_room(voice, .45, .1), .16),
                      (.20, peak_to(blow), .35), (.82, peak_to(knees), .4), (1.58, peak_to(down), .6)])
    y = d.filt(y, "highpass", 90.0)
    return peak_to(d.fade(y, 0.0, .4))


def write(name, x):
    os.makedirs(OUT, exist_ok=True)
    wavfile.write(os.path.join(OUT, name + ".wav"), SR, np.round(np.clip(x, -1.0, 1.0) * 32767.0).astype(np.int16))
    d.report(name, x)
    return x


NAMES = ("Hunt_Emerge", "Hunt_Whiff", "Hunt_Miss", "Hunt_Grab", "Hunt_Hold", "Hunt_NeckSnap", "Hunt_BodyFall", "Hunt_Hit",
         "Hunt_Death", "Hunt_Knockback")


def main():
    src = d.load(os.path.join(FOLEY, "HiderShriek.wav"))
    made = [write("Hunt_Emerge", emerge()), write("Hunt_Whiff", whiff()), write("Hunt_Miss", miss()), write("Hunt_Grab", grab()),
            write("Hunt_Hold", hold()), write("Hunt_NeckSnap", neck()), write("Hunt_BodyFall", body_fall()),
            write("Hunt_Hit", hit(src)), write("Hunt_Death", death(src)), write("Hunt_Knockback", knockback(src))]
    gap = np.zeros(int(.6 * SR))
    preview = np.concatenate([part for x in made for part in (x, gap)])
    wavfile.write(os.path.join(ROOT, "Assets", "_Art", "Import~", "sfx_hunt", "Hunt_Preview.wav"), SR,
                  np.round(np.clip(preview, -1.0, 1.0) * 32767.0).astype(np.int16))
    print("preview %.1f s: Emerge, Whiff, Miss, Grab, Hold, NeckSnap, BodyFall, Hit, Death, Knockback" % (len(preview) / SR))
    if "--install" in sys.argv:
        for name in NAMES:
            shutil.copyfile(os.path.join(OUT, name + ".wav"), os.path.join(FOLEY, name + ".wav"))
        print("installed in " + FOLEY)


main()
