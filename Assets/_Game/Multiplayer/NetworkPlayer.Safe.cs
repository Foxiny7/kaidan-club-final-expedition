using HakoOnna.Localization;
using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    // The safe (rework 第 3 节第 4 条, 7.2): E on it opens the dial's panel, four digits are typed and tried; a wrong code
    // locks it for a while and she hears it. Beside the dial (the user, 2026-12-04: “试过的保险箱组合会在保险箱界面显示，
    // 同时线索也会在保险箱界面旁边写出”): on the left the wrong codes the team has tried, newest first (HouseSafe.Tried),
    // on the right what the diaries and the calendar page have told (LocalSession.Remains.cs). Both are the same on
    // every screen: a wrong try goes to everyone at once (SafeTriedRpc), and a screen that joins later asks for the
    // whole of it with the safe's state (RequestSafeStateRpc).
    public sealed partial class NetworkPlayer
    {
        // The two sheets beside the dial: their width, how far from the dial (twice the damp paper's edge, so the
        // sheets do not lie on one another), a line of the list, and the size of its digits.
        private const float SafeSideWide = 380f, SafeSideGap = 112f, SafeTryLine = 34f, SafeTrySize = 28f;

        private bool aimedSafe, safePanel;
        private string digits = "";
        private Vector3 SafeLook => Quaternion.Euler(pitch,yaw,0) * Vector3.forward;

        private bool AimsAtSafe(Vector3 direction) =>
            float.IsFinite(direction.sqrMagnitude) && Mathf.Abs(direction.sqrMagnitude-1) < .01f &&
            SightRay(AimEye,direction,out var hit,config.SearchReach,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore) && hit.transform.IsChildOf(session.Safe.transform);

        private void OpenSafe()
        {
            safePanel = true;
            digits = "";
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        private void CloseSafe()
        {
            safePanel = false;
            Cursor.lockState = Application.isFocused ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !Application.isFocused;
        }

        private void DrawSafePrompt()
        {
            double wait = session.Safe.LockUntil - NetworkManager.ServerTime.Time;
            string label = wait > 0 ? GameText.Get("safe.locked", wait) : GameText.Get(!session.Safe.Open ? "safe.enterCode" :
                session.Safe.KeyTaken ? "safe.empty" : "safe.takeKey");
            HudSkin.Prompt(label);
        }

        // The dial: four cells for the digits (typed into a box nobody sees), 开锁 and 关闭 under them.
        private void DrawSafe()
        {
            if (session.Safe.Open || session.Safe.LockUntil > NetworkManager.ServerTime.Time) { CloseSafe(); return; }
            HudSkin.Bar(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, .45f));
            var box = new Rect(Screen.width / 2f - HudSkin.Px(280), Screen.height / 2f - HudSkin.Px(170), HudSkin.Px(560), HudSkin.Px(340));
            HudSkin.Panel(box);
            HudSkin.TextFit(new Rect(box.x + HudSkin.Px(24), box.y + HudSkin.Px(30), box.width - HudSkin.Px(48), HudSkin.Px(40)),
                GameText.Get("safe.title"), 24f, HudSkin.Paper);
            float cell = HudSkin.Px(76), gap = HudSkin.Px(20), top = box.y + HudSkin.Px(100), tall = HudSkin.Px(100);
            float left = box.center.x - (cell * 4 + gap * 3) / 2;
            GUI.SetNextControlName("SafeCode");
            string entry = HudSkin.HiddenField(new Rect(left, top, cell * 4 + gap * 3, tall), digits, 4);
            GUI.FocusControl("SafeCode");
            if (entry != digits && System.Array.TrueForAll(entry.ToCharArray(),c => c >= '0' && c <= '9'))
            {
                digits = entry;
                session.Safe.SetDigit(digits.Length == 0 ? 0 : digits[digits.Length-1]-'0');
            }
            for (int i = 0; i < 4; i++)
                HudSkin.Cell(new Rect(left + i * (cell + gap), top, cell, tall), i < digits.Length ? digits[i].ToString() : "", i == digits.Length);
            var words = new Rect(box.center.x - HudSkin.Px(200), box.yMax - HudSkin.Px(96), HudSkin.Px(180), HudSkin.Px(56));
            bool submit = HudSkin.Word(words, GameText.Get("safe.unlock"), 28f) || (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Return);
            if (submit && digits.Length == 4 && int.TryParse(digits,out int guess)) TryCodeRpc(guess,SafeLook);
            words.x = box.center.x + HudSkin.Px(20);
            if (HudSkin.Word(words, GameText.Get("safe.close"), 28f)) CloseSafe();
            // As wide as the screen leaves beside the dial (a 4:3 screen has less).
            float aside = HudSkin.Px(SafeSideGap);
            float wide = Mathf.Max(HudSkin.Px(150), Mathf.Min(HudSkin.Px(SafeSideWide), box.x - aside - HudSkin.Px(24)));
            DrawSafeTries(new Rect(box.x - aside - wide, box.y, wide, box.height));
            DrawSafeClues(new Rect(box.xMax + aside, box.y, wide, box.height));
        }

        // A sheet beside the dial: the dial's own paper, a title and a hairline under it. Returns where its lines begin.
        private static float SafeSheet(Rect sheet, string title)
        {
            HudSkin.Panel(sheet);
            HudSkin.TextFit(new Rect(sheet.x + HudSkin.Px(20), sheet.y + HudSkin.Px(22), sheet.width - HudSkin.Px(40), HudSkin.Px(34)),
                title, 20f, HudSkin.Paper);
            HudSkin.Line(sheet.x + HudSkin.Px(20), sheet.y + HudSkin.Px(62), sheet.width - HudSkin.Px(40), HudSkin.Faded(HudSkin.Paper, .42f));
            return sheet.y + HudSkin.Px(78);
        }

        // Left of the dial: the wrong codes, newest first, as many as the sheet holds; then how many earlier ones.
        private void DrawSafeTries(Rect sheet)
        {
            float top = SafeSheet(sheet, GameText.Get("safe.triedTitle")), line = HudSkin.Px(SafeTryLine);
            var tried = session.Safe.Tried;
            if (tried.Codes.Count == 0)
            {
                HudSkin.TextFit(new Rect(sheet.x + HudSkin.Px(20), top, sheet.width - HudSkin.Px(40), line),
                    GameText.Get("safe.triedNone"), 18f, HudSkin.Faded(HudSkin.Paper, .6f));
                return;
            }
            int rows = Mathf.Max(1, Mathf.FloorToInt((sheet.yMax - HudSkin.Px(22) - top) / line));
            int earlier = tried.Fit(rows, out int shown);
            for (int i = 0; i < shown; i++)
                HudSkin.Text(new Rect(sheet.x, top + i * line, sheet.width, line), SafeTries.Written(tried.Codes[i]), SafeTrySize,
                    HudSkin.Faded(HudSkin.Paper, i == 0 ? 1f : .8f), TextAnchor.MiddleCenter, HudSkin.Face.Mono);
            if (earlier > 0)
                HudSkin.TextFit(new Rect(sheet.x + HudSkin.Px(20), top + shown * line, sheet.width - HudSkin.Px(40), line),
                    GameText.Get("safe.triedEarlier", earlier), 18f, HudSkin.Faded(HudSkin.Paper, .6f));
        }

        // Right of the dial: the digits the diaries ruled out and, once the calendar page was read, the place of the
        // largest digit, in the words the task panel uses for them; or that nothing is known yet.
        private void DrawSafeClues(Rect sheet)
        {
            float top = SafeSheet(sheet, GameText.Get("safe.cluesTitle")), line = HudSkin.Px(30);
            float left = sheet.x + HudSkin.Px(20), room = sheet.width - HudSkin.Px(40);
            var digits = session.RuledOutDigits;
            int place = session.LargestPlace;
            if (digits.Length == 0 && place <= 0)
            {
                HudSkin.TextFit(new Rect(left, top, room, line), GameText.Get("safe.cluesNone"), 18f, HudSkin.Faded(HudSkin.Paper, .6f));
                return;
            }
            float y = top;
            void Clue(string words)
            {
                foreach (string part in SideLines(words, 18f, room))
                {
                    HudSkin.TextFit(new Rect(left, y, room, line), part, 18f, HudSkin.Paper);
                    y += line;
                }
                y += HudSkin.Px(10);
            }
            if (digits.Length > 0) Clue(GameText.Get("hud.ruledOut", string.Join("  ", digits)));
            if (place > 0) Clue(GameText.Get("hud.largestPlace", place));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void TryCodeRpc(int guess, Vector3 direction)
        {
            var safe = session.Safe;
            double now = NetworkManager.ServerTime.Time;
            if (searching >= 0 || explorer.Role != Role.Explorer || guess < 0 || guess > 9999 ||
                safe.Open || safe.LockUntil > now || !AimsAtSafe(direction)) return;
            // The code is the rules' (four different digits, MatchRules.Routes.cs); the safe's own only without one.
            bool correct = session.Rules.SafeCode >= 0 ? session.Rules.OpensSafe(guess) : safe.Matches(guess);
            if (!correct)
            {
                session.Hear(transform.position, session.Rules.Hunt.SafeWrongEnergy);
                // Onto the list every panel shows, whoever tried it (2026-12-04).
                if (safe.Tried.Add(guess)) SafeTriedRpc(guess);
            }
            // The safe open: her energy is full at once (the user, 2026-12-06; MatchRules.FillEnergy).
            if (correct)
            {
                session.Rules.AdvanceTo(Time.realtimeSinceStartupAsDouble);
                session.Rules.FillEnergy();
            }
            safe.Apply(correct,false,correct ? 0 : now + config.SafeLockSeconds);
            SafeChangedRpc(safe.Open,safe.KeyTaken,safe.LockUntil);
        }

        [Rpc(SendTo.NotServer)]
        private void SafeTriedRpc(int guess) => session.Safe.Tried.Add(guess);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void TakeKeyRpc(Vector3 direction)
        {
            var safe = session.Safe;
            if (!safe.Open || safe.KeyTaken || searching >= 0 || !AimsAtSafe(direction)) return;
            int slot = explorer.Receive(ItemKind.GateKey, selected.Value);
            if (slot < 0) return;
            safe.Apply(true,true,0);
            SyncGroundSlot(slot);
            SafeChangedRpc(true,true,0);
        }

        [Rpc(SendTo.NotServer)]
        private void SafeChangedRpc(bool open, bool taken, double until) => session.Safe.Apply(open,taken,until);

        // A screen that has just joined: the safe's state, and with it what its panel shows beside the dial, so that
        // someone who joined late sees the same tries and clues as everyone (2026-12-04).
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void RequestSafeStateRpc()
        {
            SafeSnapshotRpc(session.Safe.Open,session.Safe.KeyTaken,session.Safe.LockUntil);
            var tried = session.Safe.Tried.Codes;
            var codes = new int[tried.Count];
            for (int i = 0; i < codes.Length; i++) codes[i] = tried[i];
            if (codes.Length > 0 || session.RuledOutDigits.Length > 0 || session.LargestPlace > 0)
                SafeKnownRpc(codes, session.RuledOutDigits, session.LargestPlace);
        }

        [Rpc(SendTo.Owner)]
        private void SafeSnapshotRpc(bool open, bool taken, double until) => session.Safe.Apply(open,taken,until);

        [Rpc(SendTo.Owner)]
        private void SafeKnownRpc(int[] tried, int[] ruledOut, int largestPlace)
        {
            if (IsServer) return;
            session.Safe.Tried.Set(tried);
            session.KnowSafeClues(ruledOut, largestPlace);
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // HudShots: the safe's panel with a list of wrong codes on it (the host's own screen only).
        internal void ShotSafeTries(params int[] codes)
        {
            foreach (int code in codes) session.Safe.Tried.Add(code);
        }
#endif
    }
}
