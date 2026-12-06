using System;
using System.Collections.Generic;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Presentation only: replay local input after the server-confirmed input clock.
    // Server position, collisions, combat and rewards remain authoritative.
    public sealed class LocalMovementPrediction
    {
        private readonly List<(double at, Vector2 input)> inputs = new();
        private Vector2 anchor, correction, shown;
        private double anchorAt;
        private float speed;
        private int area = -1;
        private bool ready, blocked;
        public Vector2 Position => shown;
        public Vector2 Input { get; private set; }
        public bool Ready => ready;
        public Func<Vector2, Vector2, Vector2> Resolve;
        public const double MaxAhead = .5;
        public void Reset() { ready = false; inputs.Clear(); Input = Vector2.zero; correction = Vector2.zero; area = -1; }
        public void SetInput(double at, Vector2 value)
        {
            value = Vector2.ClampMagnitude(value, 1);
            Input = value;
            if (inputs.Count == 0 || inputs[inputs.Count - 1].input != value) inputs.Add((at, value));
            while (inputs.Count > 1 && inputs[1].at < at - 2) inputs.RemoveAt(0);
        }
        public void Observe(Vector2 position, double acknowledgedAt, float moveSpeed, bool locked, int nextArea, double now)
        {
            bool reset = !ready || area != nextArea || (position - anchor).sqrMagnitude > 9 || locked != blocked;
            area = nextArea; blocked = locked; speed = Mathf.Clamp(moveSpeed, 0, 30);
            anchor = position;
            // Never advance beyond a server-confirmed input clock by an unbounded amount.
            anchorAt = acknowledgedAt > 0 ? Math.Min(acknowledgedAt, now) : now;
            ready = true;
            if (reset) { correction = Vector2.zero; shown = position; inputs.Clear(); Input = Vector2.zero; }
            else correction = Vector2.ClampMagnitude(shown - Replay(now), .75f);
        }
        private Vector2 Replay(double until)
        {
            Vector2 position = anchor;
            if (blocked || speed <= 0) return position;
            until = Math.Min(until, anchorAt + MaxAhead);
            for (int i = 0; i < inputs.Count; i++)
            {
                double from = Math.Max(anchorAt, inputs[i].at);
                double to = Math.Min(until, i + 1 < inputs.Count ? inputs[i + 1].at : until);
                // Small collision steps also bound long/irregular render frames.
                while (from < to)
                {
                    float dt = (float)Math.Min(.04, to - from);
                    Vector2 delta = inputs[i].input * speed * dt;
                    position = Resolve != null ? Resolve(position, delta) : position + delta;
                    from += dt;
                }
            }
            return position;
        }
        public Vector2 Advance(double now, float dt)
        {
            if (!ready) return shown;
            if (now > anchorAt + MaxAhead) return shown;
            correction *= Mathf.Exp(-24 * Mathf.Clamp(dt, 0, .1f));
            shown = Replay(now) + correction;
            return shown;
        }
    }
}
