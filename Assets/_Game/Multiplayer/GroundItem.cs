using HakoOnna.Rules;
using Unity.Netcode;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    public sealed class GroundItem : NetworkBehaviour
    {
        public readonly NetworkVariable<ItemKind> Kind = new();

        // A player put it on the floor: dropped out of the bag, or spilled when its carrier was executed. Not the keys
        // on their key spots and not what the yamabushi spills 【建议】. Explorers' screens highlight these
        // (DropHighlight; the user, 2026-12-04: “高亮被玩家丢在地上的道具”).
        public readonly NetworkVariable<bool> Dropped = new();

        internal ItemKind DroppedKind;
        internal bool DroppedByPlayer;

        // The art's model of each kind (Resources/Items, lying on the floor with the origin under its middle). Until
        // 2026-12-01 everything on the ground was one grey box and the flashlight a plain cylinder (the user: every
        // item without textures gets them). The doll has no model of its own: it lies in a cloth bag.
        internal static string Model(ItemKind kind) => kind switch
        {
            ItemKind.Gasoline => "Item_Gasoline",
            ItemKind.WhiteWoodenStake => "Item_WhiteWoodenStake",
            ItemKind.RustyChain => "Item_RustyChain",
            ItemKind.Diary => "Item_Diary_Notebook",
            ItemKind.GateKey => "Item_GateKey",
            ItemKind.MaryDoll => "Item_Bag_Zuda",
            ItemKind.Remains => "Item_Remains",
            ItemKind.Pliers => "Item_Pliers",
            ItemKind.Flashlight => "Item_Flashlight",
            // The two notes about the well are letters (the batch-1 envelope with its letter half out).
            ItemKind.WellClue => "Item_Diary_Letter",
            ItemKind.Bag => "Item_Bag_Shingen",
            ItemKind.CalendarPage => "Item_Diary_Calendar",
            // The rest are named after their kind (ItemArtCatalog).
            _ => "Item_" + kind,
        };

        // The pawn drops things this far above the floor (NetworkPlayer.Ground).
        internal const float DropHeight = .05f;

        // Every item on the ground on this machine (the aim near one, NetworkPlayer.Search.cs GroundNearAim).
        internal static readonly System.Collections.Generic.List<GroundItem> All = new System.Collections.Generic.List<GroundItem>();
        private Collider shape;

        // The middle of what lies there: its pick-up shape's, or the point it was put down at.
        internal Vector3 Middle => shape ? shape.bounds.center : transform.position;

        public override void OnNetworkDespawn() => All.Remove(this);

        public override void OnNetworkSpawn()
        {
            All.RemoveAll(item => !item);
            if (!All.Contains(this)) All.Add(this);
            TryGetComponent(out shape);
            if (IsServer)
            {
                Kind.Value = DroppedKind;
                Dropped.Value = DroppedByPlayer;
            }
            string model = Model(Kind.Value);
            var art = model == null ? null : Resources.Load<GameObject>("Items/" + model);
            bool flashlight = Kind.Value == ItemKind.Flashlight;
            // The plain shapes stand in only when the model is missing.
            transform.Find("Flashlight").gameObject.SetActive(!art && flashlight);
            transform.Find("Parcel").gameObject.SetActive(!art && !flashlight);
            if (art)
            {
                var shown = Instantiate(art, transform, false).transform;
                shown.name = "Art";
                shown.localPosition = Vector3.down * DropHeight;
            }
            // A server without a screen draws nothing.
            if (Dropped.Value && !Application.isBatchMode) gameObject.AddComponent<DropHighlight>();
        }
    }
}
