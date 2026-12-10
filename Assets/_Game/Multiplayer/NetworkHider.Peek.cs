using System.Collections.Generic;
using HakoOnna.Localization;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace HakoOnna.Multiplayer
{
    // The peek (the user, 2026-12-05: “窥视改成蓄力，然后高亮最近的一个探索者”; 2026-12-04 it was a view through their
    // eyes). While she hides, holding the key (GameConfig.peekKey) for peekChargeSeconds marks the living explorer
    // nearest to her container: for peekMarkSeconds they show through every wall and floor in one colour, in whatever
    // view she has (her container, a room, the map's camera). Then the key has to be let go and held again. No cost
    // and no cooldown 【建议】, and the explorer is told nothing.
    //
    // Her own screen only: where the explorers are is on every client already (NetworkTransform).
    // Not during a hunt (not out, emerging or coming back), not once the match is over, not under the pause menu. A
    // talisman on her container does not stop it 【建议】: it holds her, not her sense of them.
    public sealed partial class NetworkHider
    {
        private float peekHeld;
        private bool peekSpent;          // marked: the key must be let go before the next charge
        private NetworkPlayer marked;
        private float markedUntil;
        private Material markTint;
        private readonly List<(SkinnedMeshRenderer source, SkinnedMeshRenderer copy)> markCopies = new();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool peekForced;   // the shot tool holds the key (NetworkHider.Shots.cs)
#endif

        private bool MayPeek => !hunting && Current >= 0 && !(session.Hunt && session.Hunt.Out) && !session.MatchOver;

        // Living and still in the house: the taken and the executed are marked as she takes them (NetworkPlayer.HideTaken)
        // and their pawns go soon after; those out of the gate have no pawn any more.
        private static bool Peekable(NetworkPlayer explorer) => explorer && explorer.IsSpawned && !explorer.Taken;

        // The nearest in a straight line from her container, floors and walls regardless.
        private NetworkPlayer NearestExplorer()
        {
            NetworkPlayer nearest = null;
            float best = float.PositiveInfinity;
            var from = sight.Centre(Current);
            foreach (var explorer in NetworkPlayer.All)
            {
                if (!Peekable(explorer)) continue;
                float distance = (explorer.transform.position - from).sqrMagnitude;
                if (distance < best) { best = distance; nearest = explorer; }
            }
            return nearest;
        }

        // Update, after the pause menu's and the hunt's checks: the charge, and the mark while it lasts.
        private void UpdatePeek(Keyboard kb)
        {
            bool down = kb[session.Config.peekKey].isPressed;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            down |= peekForced;
#endif
            if (!MayPeek)
            {
                EndPeek(false);
                return;
            }
            if (marked && (!Peekable(marked) || Time.unscaledTime >= markedUntil)) Unmark();
            if (!down)
            {
                peekHeld = 0f;
                peekSpent = false;
            }
            else if (!peekSpent)
            {
                peekHeld += Time.unscaledDeltaTime;
                if (peekHeld >= session.Config.peekChargeSeconds)
                {
                    peekHeld = 0f;
                    peekSpent = true;
                    var target = NearestExplorer();
                    if (target) Mark(target);
                    else feedback = "hider.peekNobody";
                }
            }
            if (marked) KeepMarked();
        }

        // The charge stops (the pause menu, the view taken for something else). `all`: the mark goes too (a hunt
        // beginning, the end of the match, the pawn going).
        private void EndPeek(bool all)
        {
            peekHeld = 0f;
            if (all || !MayPeek) Unmark();
        }

        private void Mark(NetworkPlayer target)
        {
            Unmark();
            marked = target;
            markedUntil = Time.unscaledTime + session.Config.peekMarkSeconds;
            feedback = "";
            if (!markTint)
            {
                // Her other outlines' shader (GhostSight), drawn through everything.
                markTint = new Material(Resources.Load<Shader>("GhostSilhouette")) { renderQueue = 3100 };
                markTint.SetColor("_Tint", new Color(1f, .78f, .45f, .9f));
                markTint.SetFloat("_DepthTest", (float)CompareFunction.Always);
                markTint.SetFloat("_Solid", .55f);
            }
            KeepMarked();
        }

        // A second skin on the marked explorer's bones, under her own pawn (as ShowExplorers in NetworkHider.Hunt.cs).
        // Looked for again whenever the model was rebuilt (something taken into the hands makes new parts).
        private void KeepMarked()
        {
            bool stale = markCopies.Count == 0;
            foreach (var entry in markCopies) stale |= !entry.source || !entry.copy;
            if (stale)
            {
                ClearMarkCopies();
                if (!marked.Visual) return;
                foreach (var source in marked.Visual.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (!source.sharedMesh) continue;
                    var made = new GameObject("Marked explorer");
                    made.transform.SetParent(transform, false);
                    var copy = made.AddComponent<SkinnedMeshRenderer>();
                    copy.sharedMesh = source.sharedMesh;
                    copy.bones = source.bones;
                    copy.rootBone = source.rootBone;
                    copy.localBounds = source.localBounds;
                    var tints = new Material[source.sharedMesh.subMeshCount];
                    System.Array.Fill(tints, markTint);
                    copy.sharedMaterials = tints;
                    copy.shadowCastingMode = ShadowCastingMode.Off;
                    copy.receiveShadows = false;
                    copy.allowOcclusionWhenDynamic = false;
                    markCopies.Add((source, copy));
                }
            }
            foreach (var entry in markCopies)
                entry.copy.enabled = entry.source.enabled && entry.source.gameObject.activeInHierarchy;
        }

        private void Unmark()
        {
            marked = null;
            ClearMarkCopies();
        }

        private void ClearMarkCopies()
        {
            foreach (var entry in markCopies) if (entry.copy) Destroy(entry.copy.gameObject);
            markCopies.Clear();
        }

        // OnGUI, over whatever view she has: the ring while she holds the key, then whose the mark is and for how long.
        private void DrawPeek()
        {
            if (peekHeld > 0f) HudSkin.Hold(peekHeld / Mathf.Max(.01f, session.Config.peekChargeSeconds));
            if (!marked) return;
            float left = HudSkin.Px(56), top = HudSkin.Px(96);
            string whose = session.ExplorerName(marked.MatchId, marked.Character);
            float left_ = Mathf.Max(0f, markedUntil - Time.unscaledTime);
            HudSkin.Text(new Rect(left, top, Screen.width - left * 2, HudSkin.Px(34)),
                GameText.Get("hider.peekMarked", whose, Mathf.CeilToInt(left_)), 20f, new Color(1f, .82f, .55f), TextAnchor.MiddleLeft);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // The shot tool: as if the key were held. True once an explorer is marked.
        internal bool TestPeek(bool on)
        {
            peekForced = on;
            return marked;
        }

        internal bool TestPeeking => marked;
        internal NetworkPlayer TestPeeked => marked;
#endif
    }
}
