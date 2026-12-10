using System.Collections.Generic;
using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // Her hunt on her own screen at once (the user, 2026-12-05: “所有输入都感觉有延迟”), as the explorers' walk is
    // (NetworkPlayer.Predict.cs). The server still moves her body and has the last word.
    //
    // Her player sends one input per fixed step, numbered, with running counts of the jumps and pounces asked for
    // (NetworkHider.Hunt.cs); the server takes one each step (TakeHerInput) and its snapshots say which it took last
    // (Snapshot.Ack). Her own screen on a client walks a stand-in of her body with the same input and the same step
    // (MoveBody), remembers where each input left it, and moves it by the difference when the server's answer for
    // that input comes. What the server does to her that her screen cannot know (a talisman's throw, a trap) arrives
    // the same way; over SnapDistance she is put straight there. Outside the free hunt (coming out, holding someone,
    // the way back, dead) the stand-in stops and the screen shows the server's body again.
    internal sealed partial class HuntView
    {
        private const int HerSteps = 128, MaxHerInputs = 4;
        private const float HerSnap = 1.5f, HerEase = 12f;

        // ------------------------------------------------------------------ server: her inputs in their turn

        private struct HerInput
        {
            public ushort Count;
            public Vector2 Move;
            public float Yaw;
            public byte Jumps, Pounces, Claws;
        }

        private readonly Queue<HerInput> herInputs = new Queue<HerInput>();
        private ushort herAck;
        private int seenJumps = -1, seenPounces = -1;
        private bool jumpAsked, pounceAsked;

        // Her player's keys for one fixed step (NetworkHider.Hunt.cs). `jumps`, `pounces`: how many she has asked for
        // so far, so that one lost on the way is still seen in the next.
        internal void Input(ushort count, Vector2 direction, float facing, byte jumps, byte pounceCount, byte clawCount)
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (TestDriven) return;
#endif
            if (!float.IsFinite(direction.x) || !float.IsFinite(direction.y) || !float.IsFinite(facing)) return;
            herInputs.Enqueue(new HerInput { Count = count, Move = direction, Yaw = facing, Jumps = jumps, Pounces = pounceCount, Claws = clawCount });
            // A burst after a stall: the oldest go (the counts in the rest still carry their jumps and pounces).
            while (herInputs.Count > MaxHerInputs) herInputs.Dequeue();
        }

        // Step, first: this step's input (the last one again while none waits, for a quarter second: Step).
        private void TakeHerInput()
        {
            if (herInputs.Count == 0) return;
            var input = herInputs.Dequeue();
            Steer(input.Move, input.Yaw);
            herAck = input.Count;
            if (seenJumps >= 0 && input.Jumps != seenJumps) jumpAsked = true;
            if (seenPounces >= 0 && input.Pounces != seenPounces) pounceAsked = true;
            seenJumps = input.Jumps;
            seenPounces = input.Pounces;
            TakeClaws(input.Claws);   // HuntView.Claw.cs
        }

        // A new hunt: nothing of the last one's keys is left over.
        private void ForgetHerInput()
        {
            herInputs.Clear();
            seenJumps = seenPounces = -1;
            jumpAsked = pounceAsked = false;
            ForgetClaws();
        }

        // ------------------------------------------------------------------ her own screen on a client

        private struct HerStep
        {
            public ushort Count;
            public Vector3 Position;
        }

        private readonly HerStep[] herSteps = new HerStep[HerSteps];
        private int herStepCount, herStepNext;
        private CharacterController herStandIn;
        private float standVertical, standPounce, standStun, standClaw, standYaw;
        private Vector3 standPounceDirection, standPrevious, herCorrection;
        private bool standFrozen = true;

        internal bool PredictingHer => herStandIn && !standFrozen;

        // Between the last two fixed steps, as far as this frame is past the last one, plus what is left of a correction.
        private Vector3 PredictedFeet
        {
            get
            {
                float alpha = Mathf.Clamp01((Time.time - Time.fixedTime) / Time.fixedDeltaTime);
                return Vector3.Lerp(standPrevious, herStandIn.transform.position, alpha) + herCorrection;
            }
        }

        private float PredictedYaw => standYaw;

        // Her pawn's FixedUpdate, right after the same input went to the server under `count`. `jump`, `pounce`, `claw`:
        // asked for in this step (the claw only for its recovery, in which she cannot pounce: MatchRules.ClawRecovering).
        internal void PredictHer(ushort count, Vector2 direction, float facing, bool jump, bool pounce, bool claw = false)
        {
            if (!manager || manager.IsServer || !hasState || state.Phase != HuntPhase.Hunting || session.MatchOver)
            {
                FreezeHer();
                return;
            }
            if (!herStandIn) MakeHerStandIn();
            if (standFrozen)
            {
                // Free again (or for the first time this hunt): from where the server last had her.
                PlaceHer(state.Position);
                standPrevious = state.Position;
                standVertical = state.Vertical;
                standPounce = standStun = standClaw = 0f;
                herCorrection = Vector3.zero;
                herStepCount = 0;
                standFrozen = false;
            }
            float dt = Time.fixedDeltaTime;
            standPrevious = herStandIn.transform.position;
            bool free = standStun <= 0f;
            if (free && standPounce <= 0f && pounce && standClaw <= 0f)
            {
                standPounce = session.Config.pounceSeconds;
                standPounceDirection = Quaternion.Euler(0f, facing, 0f) * Vector3.forward;
            }
            // As on the server (HuntView.Step): the pounce is looked at first, and a swing never starts in one.
            if (free && standPounce <= 0f && claw && standClaw <= 0f) standClaw = session.Config.clawCooldownSeconds;
            bool jumping = false;
            Vector3 wish;
            if (standPounce > 0f)
            {
                wish = standPounceDirection * PounceSpeed;
                standYaw = Quaternion.LookRotation(standPounceDirection).eulerAngles.y;
            }
            else
            {
                var input = Vector2.ClampMagnitude(direction, 1f);
                wish = free
                    ? Quaternion.Euler(0f, facing, 0f) * new Vector3(input.x, 0f, input.y) * (session.Config.huntSpeed * state.SpeedFactor)
                    : Vector3.zero;
                jumping = free && jump;
                if (free) standYaw = facing;
            }
            MoveBody(herStandIn, wish, ref standVertical, jumping, dt, session.Config);
            // As on the server: a pounce that ends here caught nobody (a catch comes as Holding and stops all this).
            if (standPounce > 0f)
            {
                standPounce -= dt;
                if (standPounce <= 0f) standStun = (float)settings.WhiffSeconds;
            }
            else if (standStun > 0f) standStun -= dt;
            if (standClaw > 0f) standClaw -= dt;
            herSteps[herStepNext] = new HerStep { Count = count, Position = herStandIn.transform.position };
            herStepNext = (herStepNext + 1) % HerSteps;
            herStepCount = Mathf.Min(herStepCount + 1, HerSteps);
        }

        // Apply, on every snapshot: the server's answer for input `ack`.
        private void ReconcileHer(ushort ack, Vector3 position, float fall)
        {
            if (!PredictingHer || herStepCount == 0) return;
            int found = -1;
            for (int back = 1; back <= herStepCount; back++)
            {
                int i = (herStepNext - back + HerSteps) % HerSteps;
                if (herSteps[i].Count == ack)
                {
                    found = i;
                    break;
                }
                if ((short)(herSteps[i].Count - ack) < 0) break;
            }
            if (found < 0) return;
            var error = position - herSteps[found].Position;
            if (error.sqrMagnitude < 1e-6f) return;
            var at = herStandIn.transform.position + error;
            PlaceHer(at);
            if (error.sqrMagnitude > HerSnap * HerSnap)
            {
                // Somewhere else altogether (a talisman threw her): there at once.
                standPrevious = at;
                standVertical = fall;
                herCorrection = Vector3.zero;
                herStepCount = 0;
                return;
            }
            standPrevious += error;
            herCorrection -= error;
            for (int i = found; i != herStepNext; i = (i + 1) % HerSteps)
                herSteps[i].Position += error;
        }

        // Update: a correction leaves the picture over a few frames.
        private void EaseHer()
        {
            if (PredictingHer) herCorrection = Vector3.Lerp(herCorrection, Vector3.zero, 1f - Mathf.Exp(-HerEase * Time.deltaTime));
        }

        // A talisman on her (the snapshot's Repels went up): she stands dazed on her own screen too.
        private void HerThrownBack()
        {
            standPounce = 0f;
            standStun = (float)settings.StunSeconds;
        }

        private void FreezeHer()
        {
            standFrozen = true;
            herStepCount = 0;
            herCorrection = Vector3.zero;
        }

        private void MakeHerStandIn()
        {
            var made = new GameObject("Ikuko stand-in (own screen)") { layer = 2 };   // Ignore Raycast, as her body
            herStandIn = made.AddComponent<CharacterController>();
            herStandIn.height = session.Config.huntHeight;
            herStandIn.radius = BodyRadius;
            herStandIn.center = Vector3.up * (session.Config.huntHeight * .5f);
            herStandIn.stepOffset = .15f;
            herStandIn.skinWidth = .03f;
            herStandIn.minMoveDistance = 0f;
        }

        private void PlaceHer(Vector3 at)
        {
            herStandIn.enabled = false;
            herStandIn.transform.position = at;
            herStandIn.enabled = true;
        }
    }
}
