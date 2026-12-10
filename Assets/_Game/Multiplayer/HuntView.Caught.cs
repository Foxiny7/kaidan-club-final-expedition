using System;
using System.Collections.Generic;
using HakoOnna.Art;
using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering;

namespace HakoOnna.Multiplayer
{
    // Everyone is told when she has someone (the user, 2026-12-04: “处决或者开到郁子 播放动画时，高亮被害者和郁子，
    // 同时在屏幕提示玩家”). For as long as she holds an explorer in a hunt, and for the grab of an explorer who opened
    // the container she hides in (OccupiedOpening), every other living explorer and every spectator sees the two of
    // them through the walls, wherever they are, and reads who it is at the top of the screen. Not on her own
    // screen and not on the screen of the one it is happening to: both have the thing itself in front of them.
    //
    // The hunt's case needs no news of its own: the snapshot says whom she holds, and she is the body every screen
    // shows already. The opened container is told with one small message (ToldOpened, called by the server where the
    // grab's presentation starts); there she is the model that presentation puts into the container, and on a screen
    // too far away to be shown the presentation, a copy of that model which is never drawn itself.
    internal sealed partial class HuntView
    {
        internal const string CaughtMessage = "Hako/Caught";
        // The grab at an opened container shows her for this long (OccupiedOpening.Play's 1.7 s).
        private const float OpeningShownSeconds = 1.7f;

        // ------------------------------------------------------------------ server

        // An explorer opened the container she hides in and the grab begins: every screen is told who and where.
        // (Where she hides is no secret any more at this moment: the grab gives it away.)
        internal void ToldOpened(ulong victim, int container)
        {
            if (!Server || container < 0 || container >= session.Containers.Length) return;
            double at = session.ServerNow;
            Opened(victim, container, at);
            using (var writer = new FastBufferWriter(24, Allocator.Temp))
            {
                writer.WriteValueSafe(victim);
                writer.WriteValueSafe(container);
                writer.WriteValueSafe(at);
                foreach (ulong client in manager.ConnectedClientsIds)
                    if (client != manager.LocalClientId)
                        manager.CustomMessagingManager.SendNamedMessage(CaughtMessage, client, writer);
            }
        }

        internal void ReceiveCaught(ulong sender, FastBufferReader reader)
        {
            if (!manager || manager.IsServer) return;
            try
            {
                reader.ReadValueSafe(out ulong victim);
                reader.ReadValueSafe(out int container);
                reader.ReadValueSafe(out double at);
                if (session && container >= 0 && container < session.Containers.Length) Opened(victim, container, at);
            }
            catch (OverflowException) { }
        }

        // ------------------------------------------------------------------ every screen

        private readonly List<(SkinnedMeshRenderer source, SkinnedMeshRenderer copy, bool hers)> caughtSkins = new();
        private ulong caughtVictim, caughtLineOf;
        private int caughtBox = -1;
        private double caughtAt;
        private bool caughtSawGrab;          // this screen is shown the grab itself (its own model of her was found)
        private HakoOnnaGhost caughtGhost;   // a far screen's own model of her in the container, never drawn itself
        private Component caughtHer;         // what the copies were made of
        private NetworkPlayer caughtPawn;
        private Material caughtHerTint, caughtVictimTint;
        private string caughtLine;

        private void Opened(ulong victim, int container, double at)
        {
            caughtVictim = victim;
            caughtBox = container;
            caughtAt = at;
            caughtSawGrab = false;
        }

        // LateUpdate, on every screen: who is shown through the walls now, and the line that names the caught.
        private void ShowCaught()
        {
            if (Application.isBatchMode) return;
            NetworkPlayer victim = null;
            Component ikuko = null;
            string key = null;
            if (caughtBox >= 0)
            {
                float t = (float)(session.ServerNow - caughtAt);
                if (t < -1f || t > OccupiedOpening.HandOverSeconds || session.MatchOver) caughtBox = -1;
                else if (!mine && caughtVictim != session.LocalId)
                {
                    victim = session.PawnOf(checked((long)caughtVictim));
                    ikuko = t < OpeningShownSeconds ? BoxGhost(t) : null;
                    key = "hud.caughtBox";
                }
                if (caughtGhost && (caughtBox < 0 || t >= OpeningShownSeconds)) Destroy(caughtGhost.gameObject);
            }
            if (key == null && !session.MatchOver && !mine && hasState && state.Phase == HuntPhase.Holding && state.Held >= 0 &&
                (ulong)state.Held != session.LocalId && her)
            {
                victim = heldPawn ? heldPawn : session.PawnOf(state.Held);
                ikuko = her;
                key = "hud.caughtHunt";
            }
            if (key == null || (!victim && caughtLine == null))
            {
                if (caughtLine != null || caughtSkins.Count > 0 || caughtGhost) EndCaught();
                return;
            }
            if (victim && (caughtLine == null || caughtLineOf != victim.MatchId))
            {
                caughtLineOf = victim.MatchId;
                // The character and the player (the user, 2026-12-04: “游戏内带上游戏ID”).
                caughtLine = GameText.Get(key, session.ExplorerName(victim.MatchId, victim.Character));
                UiSound.Play(UiSound.Cue.Notice);   // heard once as the line comes up
            }
            if (ikuko != caughtHer || victim != caughtPawn)
            {
                DropSkins();
                caughtHer = ikuko;
                caughtPawn = victim;
                if (ikuko) Skin(ikuko, true);
                if (victim && victim.Visual) Skin(victim.Visual, false);
            }
            for (int i = caughtSkins.Count - 1; i >= 0; i--)
            {
                var (source, copy, hers) = caughtSkins[i];
                if (!source)
                {
                    // The model is gone (the grab is over, the pawn was taken away): so is its outline.
                    if (copy) Destroy(copy.gameObject);
                    caughtSkins.RemoveAt(i);
                    continue;
                }
                // Hers: always (a far screen's own model of her is not drawn itself). The explorer's: while the body is.
                copy.enabled = hers || (source.enabled && source.gameObject.activeInHierarchy);
            }
        }

        // Her at the opened container: the model the grab's presentation put there on this screen, else this
        // screen's own, which moves as that one does (out and back in) and shows only as the outline.
        private HakoOnnaGhost BoxGhost(float t)
        {
            var visual = session.Containers[caughtBox];
            var root = visual.transform.parent ? visual.transform.parent : visual.transform;
            foreach (var ghost in root.GetComponentsInChildren<HakoOnnaGhost>(true))
            {
                if (ghost == caughtGhost || ghost == bursting || ghost == drawingIn) continue;
                caughtSawGrab = true;
                if (caughtGhost) Destroy(caughtGhost.gameObject);
                caughtGhost = null;
                return ghost;
            }
            if (caughtSawGrab) return null;   // the presentation has taken its model away again
            int kind = HakoOnnaGhost.KindIndex(root);
            if (kind < 0) return null;
            if (!caughtGhost)
            {
                caughtGhost = HakoOnnaGhost.Spawn(visual);
                foreach (var renderer in caughtGhost.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
            }
            // The times of OccupiedOpening.Play. A chest of drawers has its own pose there: here she stays curled up.
            if (HakoOnnaGhost.Kinds[kind] != "Tansu")
                caughtGhost.Lunge = Mathf.SmoothStep(0f, 1f, (t - .12f) / .24f) * (1f - Mathf.SmoothStep(0f, 1f, (t - 1.1f) / .3f));
            return caughtGhost;
        }

        // A second skin on the model's bones, drawn through everything in one colour (as her own screen shows the
        // explorers in the final hunt, NetworkHider.ShowExplorers). It hangs under the session, not under the model.
        private void Skin(Component model, bool hers)
        {
            ref var tint = ref hers ? ref caughtHerTint : ref caughtVictimTint;
            if (!tint)
            {
                tint = new Material(Resources.Load<Shader>("GhostSilhouette")) { renderQueue = 3100 };
                // 【占位】 Her in the red of her other outlines, the caught in the HUD's paper white.
                tint.SetColor("_Tint", hers ? new Color(1f, .2f, .14f, .85f) : new Color(.91f, .88f, .82f, .8f));
                tint.SetFloat("_DepthTest", (float)CompareFunction.Always);
                tint.SetFloat("_Solid", .5f);
            }
            foreach (var source in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!source.sharedMesh) continue;
                var made = new GameObject(hers ? "Caught: Ikuko" : "Caught: explorer");
                made.transform.SetParent(transform, false);
                var copy = made.AddComponent<SkinnedMeshRenderer>();
                copy.sharedMesh = source.sharedMesh;
                copy.bones = source.bones;
                copy.rootBone = source.rootBone;
                copy.localBounds = source.localBounds;
                var tints = new Material[source.sharedMesh.subMeshCount];
                Array.Fill(tints, tint);
                copy.sharedMaterials = tints;
                copy.shadowCastingMode = ShadowCastingMode.Off;
                copy.receiveShadows = false;
                copy.allowOcclusionWhenDynamic = false;
                caughtSkins.Add((source, copy, hers));
            }
        }

        private void DropSkins()
        {
            foreach (var entry in caughtSkins) if (entry.copy) Destroy(entry.copy.gameObject);
            caughtSkins.Clear();
            caughtHer = null;
            caughtPawn = null;
        }

        // It is over on this screen; an opened container's news stays until its time is up (ShowCaught).
        private void EndCaught()
        {
            DropSkins();
            if (caughtGhost) Destroy(caughtGhost.gameObject);
            caughtGhost = null;
            caughtLine = null;
        }

        private void ClearCaught()
        {
            EndCaught();
            caughtBox = -1;
            if (caughtHerTint) Destroy(caughtHerTint);
            if (caughtVictimTint) Destroy(caughtVictimTint);
            caughtHerTint = caughtVictimTint = null;
        }

        // The line that names the caught, at the top of the screen (【建议】 the place: clear of the aim, the task
        // card on the left and the teammates on the right). Under the pause menu it goes, like the rest of the HUD.
        private void OnGUI()
        {
            if (caughtLine == null || Application.isBatchMode || GameMenu.Open || !session || session.MatchOver) return;
            UiText.Begin();
            HudSkin.Note(HudSkin.Px(132), caughtLine, 24f);
        }
    }
}
