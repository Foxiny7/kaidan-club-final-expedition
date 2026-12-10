using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace HakoOnna.Multiplayer
{
    // A teammate in her hands, right in front of an explorer who carries a talisman (the user, 2026-12-04:
    // “如果队友被处决，刚好在面前，提示使用符救队友，并且还会直接打断箱女这次猎杀”). The explorer is told so under
    // the aim, with the teammate's name, and E sticks the talisman on her from wherever it lies in the bag: no need
    // to find its place first. While the line shows, E does this and nothing else. The left button with the talisman
    // in hand works as before (OfudaOnHerRpc), and both end her hunt (MatchRules.Repel: she is walked back with the
    // energy she has left; in the final hunt the teammate is only freed).
    public sealed partial class NetworkPlayer
    {
        private int rescueOfferedAt = -10;   // the frame the line was last due
        private float rescueAskedAt = -10f;
        private string rescueName = "";

        // Owner, from UseItems before any other key. True: E was the talisman's.
        private bool MateRescueKey(Keyboard keyboard, bool free, Vector3 direction)
        {
            if (!free || use != Use.None || !MateToRescue(direction, out var mate)) return false;
            rescueOfferedAt = Time.frameCount;
            // The character's name alone: the line sits under the aim and has to stay short 【建议】 (everywhere else in
            // the match the player's name goes with it, 2026-12-04).
            rescueName = UiText.Explorer(mate.Character);
            if (!keyboard.eKey.wasPressedThisFrame) return false;
            if (Time.unscaledTime - rescueAskedAt > .3f)
            {
                rescueAskedAt = Time.unscaledTime;
                RescueMateRpc(direction);
            }
            return true;
        }

        // As the server will judge it (RescueMateRpc): she holds someone else, a talisman is in the bag, and she is
        // within the talisman's reach in front of the eyes with nothing between.
        private bool MateToRescue(Vector3 direction, out NetworkPlayer mate)
        {
            mate = null;
            var hunt = session.Hunt;
            if (!hunt || heldInHunt || taken || session.MatchOver || hunt.Phase != HuntPhase.Holding || Carried(ItemKind.Ofuda) <= 0)
                return false;
            long held = hunt.Held;
            if (held < 0 || (ulong)held == MatchId) return false;
            mate = session.PawnOf(held);
            return mate && HerWithin(direction, config.ofudaReach, 50f);
        }

        // From DrawItemHud. True: the line under the aim is this one.
        private bool DrawMateRescue()
        {
            if (Time.frameCount - rescueOfferedAt > 1 || hold != Hold.None || use != Use.None) return false;
            HudSkin.Prompt(GameText.Get("hud.rescueMate", rescueName));
            return true;
        }

        // The same judgement as a talisman pushed on her by hand (OfudaOnHerRpc), but for one anywhere in the bag,
        // and only while she holds somebody else.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RescueMateRpc(Vector3 direction)
        {
            if (!ItemActor || !Unit(direction)) return;
            var rules = session.Rules;
            rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
            int freed = rules.Held;
            if (rules.Phase != HuntPhase.Holding || freed < 0 || freed == PlayerId || !AimsAtHer(direction, config.ofudaReach, 50f)) return;
            bool inHand = HeldNow == ItemKind.Ofuda;
            if (!rules.SpendOfudaOnHer(PlayerId)) return;
            // In hand: the hands push it on her as ever. From the bag there is no hand action for it: its sound only.
            if (inHand) PlayHands(HandsAct.Use, 1);
            else ItemSoundRpc(ItemCue.Ofuda);
            SyncBag();
            session.Hunt.Repel(true);
            // Rework 7.14, Daisuke: a teammate saved with a talisman inside the six seconds.
            if (Seat == 0) CompletePersonal();
        }
    }
}
