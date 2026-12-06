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
        // Predicted dodges on the same input clock: a fixed velocity that overrides walking input.
        private readonly List<(double at, double until, Vector2 velocity)> dashes = new();
        private Vector2 anchor, correction, shown;
        private double anchorAt;
        private float speed;
        private int area = -1;
        private bool ready, blocked;
        public Vector2 Position => shown;
        public Vector2 Input { get; private set; }
        public bool Ready => ready;
        // True only for server locks that prediction does not cover (skills, menus, knockback, death).
        public bool Locked => blocked;
        public Func<Vector2, Vector2, Vector2> Resolve;
        public const double MaxAhead = .5;
        private const double DashMatchWindow = .6;
        public void Reset() { ready = false; inputs.Clear(); dashes.Clear(); Input = Vector2.zero; correction = Vector2.zero; area = -1; }
        public void SetInput(double at, Vector2 value)
        {
            value = Vector2.ClampMagnitude(value, 1);
            Input = value;
            if (inputs.Count == 0 || inputs[inputs.Count - 1].input != value) inputs.Add((at, value));
            while (inputs.Count > 1 && inputs[1].at < at - 2) inputs.RemoveAt(0);
        }
        public void StartDash(double at, Vector2 velocity, double duration)
        {
            dashes.Add((at, at + duration, velocity));
            dashes.RemoveAll(d => d.until < at - 2);
        }
        public void Observe(Vector2 position, double acknowledgedAt, float moveSpeed, bool locked, int nextArea, double now)
            => Observe(position, acknowledgedAt, moveSpeed, locked, false, nextArea, now);
        public void Observe(Vector2 position, double acknowledgedAt, float moveSpeed, bool locked, bool dashing, int nextArea, double now)
        {
            // A server dodge we already predicted is not a lock: keep replaying through it instead of snapping.
            bool predictedDash = dashing && dashes.Exists(d => d.until > now - DashMatchWindow);
            bool effectiveLock = locked && !predictedDash;
            bool reset = !ready || area != nextArea || (position - anchor).sqrMagnitude > 9 || effectiveLock != blocked;
            area = nextArea; blocked = effectiveLock; speed = Mathf.Clamp(moveSpeed, 0, 30);
            anchor = position;
            // Never advance beyond a server-confirmed input clock by an unbounded amount.
            anchorAt = acknowledgedAt > 0 ? Math.Min(acknowledgedAt, now) : now;
            ready = true;
            if (reset) { correction = Vector2.zero; shown = position; inputs.Clear(); dashes.Clear(); Input = Vector2.zero; }
            else correction = Vector2.ClampMagnitude(shown - Replay(now), .75f);
        }
        private Vector2 Replay(double until)
        {
            Vector2 position = anchor;
            if (blocked) return position;
            until = Math.Min(until, anchorAt + MaxAhead);
            double time = anchorAt;
            while (time < until)
            {
                double next = until;
                Vector2 velocity = Velocity(time, ref next);
                // Small collision steps also bound long/irregular render frames.
                int steps = Math.Max(1, (int)Math.Ceiling((next - time) / .04));
                float dt = (float)((next - time) / steps);
                if (velocity != Vector2.zero)
                    for (int i = 0; i < steps; i++)
                    {
                        Vector2 delta = velocity * dt;
                        position = Resolve != null ? Resolve(position, delta) : position + delta;
                    }
                time = next;
            }
            return position;
        }
        // Velocity at a moment on the input clock, and the next moment it can change.
        private Vector2 Velocity(double time, ref double next)
        {
            foreach (var dash in dashes)
            {
                if (time >= dash.at && time < dash.until) { next = Math.Min(next, dash.until); return dash.velocity; }
                if (dash.at > time) next = Math.Min(next, dash.at);
            }
            Vector2 input = Vector2.zero;
            foreach (var entry in inputs)
            {
                if (entry.at <= time) input = entry.input;
                else { next = Math.Min(next, entry.at); break; }
            }
            return input * speed;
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
