using System;
using System.Collections.Generic;
using UnityEngine;

namespace HakoOnna.Art
{
    /// <summary>
    /// 房间图：这栋房子有哪些房间、哪些房间相邻、每个容器在哪个房间。
    /// 由 HouseBlockoutGenerator 生成场景时写好，挂在 House_Blockout/Gameplay/HouseGraph 上。
    /// 玩法代码只读它，不要再按物体名字推断房间。
    /// <para>相邻（Link）的含义是“藏匿者一次普通转移够得着”：共用一面墙，或者中间只隔一段没有容器的走廊，
    /// 或者由楼梯 / 后院连着。和有没有门无关。</para>
    /// <para>楼梯、后院连着的两个房间（2026-12-03 用户定）：只有 <see cref="crossings"/> 里的那一对容器之间能转移，
    /// 跨楼层、跨主屋和土蔵都只走这几对。</para>
    /// <para>同一层、同一栋的相邻房间（2026-12-04 用户定，改掉 12-03 的“任意两个容器”：“每次只可以移动到同一房间的容器，
    /// 或者隔壁房间离你当前容器最近的一个容器”）：只能去那个房间里离她现在的容器最近的那一个（<see cref="NearestIn"/>）。
    /// 所以转移是有方向的：a 能到 b，b 不一定能直接回 a。规则只写在 <see cref="CanTransfer"/> 里，服务器和她的界面都用它。</para>
    /// </summary>
    public sealed class HouseGraph : MonoBehaviour
    {
        public enum LinkKind
        {
            /// <summary>同一层楼、同一栋建筑里的相邻房间。</summary>
            Wall,
            /// <summary>楼梯连着的上下两层。</summary>
            Stairs,
            /// <summary>隔着后院的主屋和土蔵。</summary>
            Yard,
        }

        [Serializable]
        public struct RoomInfo
        {
            public string id;        // "Zashiki"
            public string label;     // "座敷"
            public int floor;        // 0 = 一楼，1 = 二楼
            public int building;     // 0 = 主屋，1 = 土蔵
            public Vector3 center;   // 地板中心（世界坐标）
            public Vector2 size;     // x 方向、z 方向的尺寸
            public float ceilingY;   // 天花板高度（世界坐标）
            public bool hasContainers;
            public Transform vantage; // 俯视机位（位置 + 朝向）；没有容器的房间为空
        }

        [Serializable]
        public struct Link
        {
            public int a, b;
            public LinkKind kind;
        }

        /// <summary>楼梯、后院的固定通道：两个容器（containers 的下标），各在楼梯 / 后院连着的一个房间里。</summary>
        [Serializable]
        public struct Crossing
        {
            public int a, b;
        }

        /// <summary>走廊的枢纽容器（2026-12-05 用户定）：box（containers 的下标）一次就能到 room 里的任意一个容器，
        /// room 里的任意一个容器也能一次回到 box（<see cref="CanTransfer"/>）。</summary>
        [Serializable]
        public struct Hub
        {
            public int box, room;
        }

        /// <summary>容器所在的区域：主屋一楼、主屋二楼、土蔵（<see cref="AreaOf"/>）。</summary>
        public const int GroundFloor = 0, UpperFloor = 1, Storehouse = 2;

        public RoomInfo[] rooms = Array.Empty<RoomInfo>();
        public Link[] links = Array.Empty<Link>();
        /// <summary>全部容器，顺序和 House_Blockout/Containers 下 GetComponentsInChildren 的顺序一致。</summary>
        public ContainerVisual[] containers = Array.Empty<ContainerVisual>();
        /// <summary>containers[i] 所在的房间下标。</summary>
        public int[] containerRoom = Array.Empty<int>();
        /// <summary>楼梯、后院只能走的那几对容器（见 <see cref="Crossing"/>）。为空时（旧场景）楼梯、后院连着的房间任意容器都能去。</summary>
        public Crossing[] crossings = Array.Empty<Crossing>();
        /// <summary>二楼走廊的枢纽容器（见 <see cref="Hub"/>）。为空时（旧场景）没有这条规则。</summary>
        public Hub[] hubs = Array.Empty<Hub>();

        int[,] hops;
        /// <summary>nearest[容器 * rooms.Length + 房间]：见 <see cref="NearestIn"/>。容器不会动，第一次用到时算一遍。</summary>
        int[] nearest;

        public int RoomIndex(string id)
        {
            for (int i = 0; i < rooms.Length; i++)
                if (rooms[i].id == id) return i;
            return -1;
        }

        public int RoomOf(int container) => container >= 0 && container < containerRoom.Length ? containerRoom[container] : -1;

        public int RoomOf(ContainerVisual container) => RoomOf(Array.IndexOf(containers, container));

        /// <summary>这一点在哪个房间里（按平面范围和高度判断）；不在任何房间里（院子、屋外）返回 -1。</summary>
        public int RoomAt(Vector3 p)
        {
            int best = -1;
            float bestDrop = float.MaxValue;
            for (int i = 0; i < rooms.Length; i++)
            {
                var r = rooms[i];
                if (Mathf.Abs(p.x - r.center.x) > r.size.x * .5f || Mathf.Abs(p.z - r.center.z) > r.size.y * .5f) continue;
                float drop = p.y - r.center.y;
                if (drop < -.6f || p.y > r.ceilingY + .3f || drop >= bestDrop) continue;
                bestDrop = drop;
                best = i;
            }
            return best;
        }

        /// <summary>两个房间之间的连接；不相邻返回 false。</summary>
        public bool TryGetLink(int roomA, int roomB, out LinkKind kind)
        {
            foreach (var l in links)
                if ((l.a == roomA && l.b == roomB) || (l.a == roomB && l.b == roomA))
                {
                    kind = l.kind;
                    return true;
                }
            kind = LinkKind.Wall;
            return false;
        }

        public bool Adjacent(int roomA, int roomB) => roomA != roomB && TryGetLink(roomA, roomB, out _);

        /// <summary>和这个房间相邻的房间（下标）。</summary>
        public void Neighbours(int room, List<int> result)
        {
            result.Clear();
            foreach (var l in links)
            {
                if (l.a == room) result.Add(l.b);
                else if (l.b == room) result.Add(l.a);
            }
        }

        /// <summary>
        /// 一次转移能不能从容器 from 到容器 to（2026-12-04 用户定）：同房间的任意一个；同一层、同一栋的相邻房间只有
        /// 离 from 最近的那一个（<see cref="NearestIn"/>）；楼梯、后院连着的房间只走 <see cref="crossings"/> 里的那一对。
        /// 二楼走廊的枢纽容器（<see cref="hubs"/>，2026-12-05）到它那几个房间的任意容器，那些容器也能回到它。
        /// 不看容器这会儿能不能藏：最近的那个正被人翻着，这个房间这会儿就去不了【建议】。
        /// </summary>
        public bool CanTransfer(int from, int to)
        {
            int a = RoomOf(from), b = RoomOf(to);
            if (from == to || a < 0 || b < 0) return false;
            if (a == b) return true;
            if (HubReaches(from, b) || HubReaches(to, a)) return true;
            if (!TryGetLink(a, b, out var kind)) return false;
            if (kind == LinkKind.Wall) return NearestIn(from, b) == to;
            return crossings.Length == 0 || IsCrossing(from, to);
        }

        /// <summary>
        /// 房间 room 里离容器 from 最近的那个容器（from 自己不算）：两个容器位置（ContainerVisual 的 transform）之间的直线距离，
        /// 一样近取下标小的。那个房间没有别的容器返回 -1。
        /// </summary>
        public int NearestIn(int from, int room)
        {
            if (from < 0 || from >= containers.Length || room < 0 || room >= rooms.Length) return -1;
            if (nearest == null || nearest.Length != containers.Length * rooms.Length) BuildNearest();
            return nearest[from * rooms.Length + room];
        }

        void BuildNearest()
        {
            int count = containers.Length, width = rooms.Length;
            nearest = new int[count * width];
            var best = new float[count * width];
            for (int i = 0; i < nearest.Length; i++)
            {
                nearest[i] = -1;
                best[i] = float.PositiveInfinity;
            }
            var at = new Vector3[count];
            for (int i = 0; i < count; i++)
                if (containers[i]) at[i] = containers[i].transform.position;
            for (int from = 0; from < count; from++)
                for (int to = 0; to < count; to++)
                {
                    int room = RoomOf(to);
                    if (to == from || room < 0 || room >= width || !containers[from] || !containers[to]) continue;
                    float distance = (at[to] - at[from]).sqrMagnitude;
                    // 严格小于：一样近时留下下标小的
                    if (distance < best[from * width + room])
                    {
                        best[from * width + room] = distance;
                        nearest[from * width + room] = to;
                    }
                }
        }

        /// <summary>容器 box 是不是一个通到房间 room 的枢纽（<see cref="Hub"/>）。</summary>
        public bool HubReaches(int box, int room)
        {
            foreach (var h in hubs)
                if (h.box == box && h.room == room) return true;
            return false;
        }

        /// <summary>from、to 是不是一对楼梯 / 后院的固定通道（不分先后）。</summary>
        public bool IsCrossing(int from, int to)
        {
            foreach (var c in crossings)
                if ((c.a == from && c.b == to) || (c.a == to && c.b == from)) return true;
            return false;
        }

        /// <summary>楼梯 / 后院连着的两个房间之间的那一对容器；没有返回 false。</summary>
        public bool TryGetCrossing(int roomA, int roomB, out int boxA, out int boxB)
        {
            foreach (var c in crossings)
            {
                int ra = RoomOf(c.a), rb = RoomOf(c.b);
                if (ra == roomA && rb == roomB) { boxA = c.a; boxB = c.b; return true; }
                if (ra == roomB && rb == roomA) { boxA = c.b; boxB = c.a; return true; }
            }
            boxA = boxB = -1;
            return false;
        }

        /// <summary>容器在哪个区域：<see cref="GroundFloor"/>、<see cref="UpperFloor"/> 或 <see cref="Storehouse"/>；不认识的容器为 -1。</summary>
        public int AreaOf(int container)
        {
            int room = RoomOf(container);
            if (room < 0) return -1;
            return rooms[room].building == 1 ? Storehouse : rooms[room].floor == 1 ? UpperFloor : GroundFloor;
        }

        /// <summary>从容器 from 出发，到每个容器最少要转移几次（按 <see cref="CanTransfer"/>，不管容器现在能不能藏）；
        /// 自己为 0，走不到为 -1。result 的长度要等于容器数。</summary>
        public void Transfers(int from, int[] result)
        {
            for (int i = 0; i < result.Length; i++) result[i] = -1;
            if (from < 0 || from >= result.Length) return;
            result[from] = 0;
            var queue = new Queue<int>();
            queue.Enqueue(from);
            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                for (int v = 0; v < result.Length; v++)
                {
                    if (result[v] >= 0 || !CanTransfer(u, v)) continue;
                    result[v] = result[u] + 1;
                    queue.Enqueue(v);
                }
            }
        }

        /// <summary>反过来：从每个容器出发，到容器 to 最少要转移几次（to 自己为 0，到不了为 -1）。
        /// 2026-12-04 起转移有方向（见 <see cref="CanTransfer"/>），“到 to 去”和“从 to 来”的次数不一定一样。result 的长度要等于容器数。</summary>
        public void TransfersTo(int to, int[] result)
        {
            for (int i = 0; i < result.Length; i++) result[i] = -1;
            if (to < 0 || to >= result.Length) return;
            result[to] = 0;
            var queue = new Queue<int>();
            queue.Enqueue(to);
            while (queue.Count > 0)
            {
                int v = queue.Dequeue();
                for (int u = 0; u < result.Length; u++)
                {
                    if (result[u] >= 0 || !CanTransfer(u, v)) continue;
                    result[u] = result[v] + 1;
                    queue.Enqueue(u);
                }
            }
        }

        /// <summary>从 roomA 到 roomB 最少要换几次房间；同一个房间为 0，走不到为 -1。</summary>
        public int Hops(int roomA, int roomB)
        {
            if (roomA < 0 || roomB < 0 || roomA >= rooms.Length || roomB >= rooms.Length) return -1;
            if (hops == null || hops.GetLength(0) != rooms.Length) BuildHops();
            return hops[roomA, roomB];
        }

        /// <summary>从 room 出发到最近的、满足 goal 的房间要换几次房间（自己满足为 0，走不到为 -1）。</summary>
        public int HopsTo(int room, Predicate<int> goal)
        {
            int best = -1;
            for (int i = 0; i < rooms.Length; i++)
            {
                if (!goal(i)) continue;
                int h = Hops(room, i);
                if (h >= 0 && (best < 0 || h < best)) best = h;
            }
            return best;
        }

        /// <summary>
        /// 方向徽标用：从 room 走到相邻的 neighbour，离“满足 goal 的房间”是不是近了一步。
        /// 例：goal = 二楼的房间，返回 true 的那个相邻房间上画一个 ↑。
        /// </summary>
        public bool LeadsToward(int room, int neighbour, Predicate<int> goal)
        {
            int here = HopsTo(room, goal), there = HopsTo(neighbour, goal);
            return here > 0 && there >= 0 && there < here;
        }

        void BuildHops()
        {
            int n = rooms.Length;
            hops = new int[n, n];
            var queue = new Queue<int>();
            var near = new List<int>();
            for (int s = 0; s < n; s++)
            {
                for (int i = 0; i < n; i++) hops[s, i] = -1;
                hops[s, s] = 0;
                queue.Clear();
                queue.Enqueue(s);
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    Neighbours(u, near);
                    foreach (int v in near)
                    {
                        if (hops[s, v] >= 0) continue;
                        hops[s, v] = hops[s, u] + 1;
                        queue.Enqueue(v);
                    }
                }
            }
        }

        void OnValidate()
        {
            hops = null;
            nearest = null;
        }
    }
}
