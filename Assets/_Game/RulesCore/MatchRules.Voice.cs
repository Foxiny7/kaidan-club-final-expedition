namespace HakoOnna.Rules
{
    // Whose microphone goes where (the game's own voice, VoiceChat). Two channels that never mix:
    //  - the living explorers talk in the house, from their mouths and over the walkie-talkies (MatchRules.Radio.cs);
    //    she hears them and their talking feeds her; the dead hear what the teammate they watch hears;
    //  - the dead talk among themselves (the user, 2026-12-04: “另外死亡之后死者可以交流”), from nowhere in
    //    particular, and with her (the user, 2026-12-05: “现在死者能和郁子对话”): she is on their channel, talks to
    //    them and hears them. The living never hear either, and none of it is a sound in the house: no energy for her.
    // Those who walked out of the gate are out of the voice altogether, as before (the user, 2026-12-03:
    // “逃出去的人不能继续通话”): they neither talk nor hear, the dead included. So are those whose connection went.
    // In a match her microphone goes to the dead only. The server asks these for every frame; where the ears are is
    // its own business.
    public enum VoiceChannel { None, Living, Dead }

    public sealed partial class MatchRules
    {
        // The channel this player's microphone goes out on. Hers: the dead's (2026-12-05). Ids the match never had:
        // none.
        public VoiceChannel VoiceOf(int playerId)
        {
            if (!fates.TryGetValue(playerId, out var fate)) return IsHer(playerId) ? VoiceChannel.Dead : VoiceChannel.None;
            return fate == Fate.Alive ? VoiceChannel.Living : fate == Fate.Taken ? VoiceChannel.Dead : VoiceChannel.None;
        }

        // May a frame from `talker` be sent to `listener` at all? (For the living channel the server still asks
        // whether the listener's ears are near enough.) Nobody is sent their own voice.
        public bool VoiceReaches(int talker, int listener)
        {
            if (talker == listener) return false;
            switch (VoiceOf(talker))
            {
                // Everyone in the house: the living, her (not in the fates), and the dead through the one they watch.
                case VoiceChannel.Living:
                    return !fates.TryGetValue(listener, out var fate) ? IsHer(listener) : fate == Fate.Alive || fate == Fate.Taken;
                // Only the other dead, and her (she is on their channel).
                case VoiceChannel.Dead:
                    return VoiceOf(listener) == VoiceChannel.Dead;
                default:
                    return false;
            }
        }

        // What `seconds` of this player's talking are worth to her before distance and walls (Heard): the living's
        // only. The dead make no sound in the house, and nor does she talking to them.
        public double VoiceEnergy(int talker, double seconds) =>
            VoiceOf(talker) == VoiceChannel.Living && seconds > 0 ? hunt.VoicePerSecond * seconds : 0;

        private bool IsHer(int playerId) => players.TryGetValue(playerId, out var player) && player.Role == Role.HakoOnna;
    }
}
