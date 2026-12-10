using HakoOnna.Rules;
using UnityEngine;

namespace HakoOnna.Multiplayer
{
    internal sealed class HouseSafe : MonoBehaviour
    {
        internal bool Open { get; private set; }
        internal bool KeyTaken { get; private set; }
        internal double LockUntil { get; private set; }
        // The wrong codes the team has tried in this match, newest first (the user, 2026-12-04: “试过的保险箱组合会在
        // 保险箱界面显示”). The server's list is the true one; the others' are copies of it (NetworkPlayer.Safe.cs).
        internal SafeTries Tried { get; } = new SafeTries();
        private int combination;
        private Transform door, dial, handle, key;
        private float angle;

        internal void Bind(Transform parcel)
        {
            door = transform.Find("Door");
            dial = door.Find("Dial");
            handle = door.Find("Handle");
            key = Instantiate(parcel, transform.Find("KeyAnchor"), false);
            key.localPosition = Vector3.zero;
            key.gameObject.SetActive(false);
        }

        internal void ResetMatch(bool server)
        {
            combination = server ? Random.Range(0,10000) : -1;
            Tried.Clear();
            Apply(false,false,0);
            angle = 0;
            Animate();
            SetDigit(0);
        }

        internal bool Matches(int guess) => guess >= 0 && guess < 10000 && guess == combination;
        internal void SetDigit(int digit) => dial.localRotation = Quaternion.Euler(0,0,digit * 36f);

        internal void Apply(bool open, bool taken, double until)
        {
            Open = open;
            KeyTaken = taken;
            LockUntil = until;
            key.gameObject.SetActive(open && !taken);
        }

        private void Update()
        {
            float next = Mathf.MoveTowards(angle,Open ? 105 : 0,Time.deltaTime * 140);
            if (angle == next) return;
            angle = next;
            Animate();
        }

        private void Animate()
        {
            door.localRotation = Quaternion.Euler(0,angle,0);
            handle.localRotation = Quaternion.Euler(0,0,-Mathf.Min(42,angle*2));
        }
    }
}
