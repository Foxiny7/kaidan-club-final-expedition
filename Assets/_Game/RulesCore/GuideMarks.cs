namespace HakoOnna.Rules
{
    // The guide markers on an explorer's own screen (the user, 2026-12-04, after the first playtest: “持有火柴时会用图标
    // 标注最近的可点燃的灯”, “持有钥匙会标注最近可交互的容器或者房间”). Nothing of a match changes by them and nothing
    // travels: each screen works them out from what its own player carries and what everyone can see of the house
    // (which lamps burn, which padlocks hang, which doors are locked). Drawn by NetworkPlayer.Marks.cs; here only
    // what marks what, and which of several candidates is the nearest.
    public static class GuideMarks
    {
        // One marker for each: an oil lamp that is not lit, a container with its padlock on, a locked room door, a
        // locked glass door to the main garden.
        public enum Target { Lamp, Padlock, RoomDoor, GardenDoor }

        public const int Targets = 4;

        // What a thing in the bag marks; null: nothing. The gate key marks nothing: the gate is a task point already.
        public static Target? Marks(ItemKind kind)
        {
            switch (kind)
            {
                case ItemKind.Matches: return Target.Lamp;
                case ItemKind.BoxKey: return Target.Padlock;
                case ItemKind.RoomKey: return Target.RoomDoor;
                case ItemKind.GardenKey: return Target.GardenDoor;
                default: return null;
            }
        }

        // The thing that has to be in the bag for a marker.
        public static ItemKind Carried(Target target) =>
            target == Target.Lamp ? ItemKind.Matches : target == Target.Padlock ? ItemKind.BoxKey :
            target == Target.RoomDoor ? ItemKind.RoomKey : ItemKind.GardenKey;

        // The nearest of `count` candidates by the way on foot. walk[i]: how long the way to candidate i is in metres,
        // below 0 when no way was found; blocked[i]: that way only goes through a locked door (another one than the
        // candidate itself). A clear way comes before any way through a locked door (【建议】: what cannot be walked to
        // yet is marked only when nothing else is left), then the shorter one; of two the same, the earlier.
        // -1: no candidate has a way, and the caller falls back on the straight line (【建议】).
        public static int Nearest(float[] walk, bool[] blocked, int count)
        {
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (walk[i] < 0f) continue;
                if (best >= 0 && (blocked[i] != blocked[best] ? blocked[i] : walk[i] >= walk[best])) continue;
                best = i;
            }
            return best;
        }
    }
}
