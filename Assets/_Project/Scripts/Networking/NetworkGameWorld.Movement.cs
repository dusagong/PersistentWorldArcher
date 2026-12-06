using System;
using System.Collections.Generic;
using PersistentWorld.Combat;
using PersistentWorld.Player;
using UnityEngine;

namespace PersistentWorld.Networking
{
    public sealed partial class NetworkGameWorld
    {
        private readonly Dictionary<ulong, (double sent, double received)> movementClocks = new();
        private readonly LocalMovementPrediction localPrediction = new();
        private readonly RaycastHit2D[] movementHits = new RaycastHit2D[64];
        internal Vector2 LocalMovement { get; private set; }
        private int inputFrame = -1;
        private double inputChangedAt;
        private Vector2 inputDirection;
        private bool responsePending;
        private double predictedDodgeAt = double.NegativeInfinity;
        // Start the dodge on screen when Space is sent, if the server will accept it (same checks as TryBackstep).
        // The server still runs the real dodge; its position replaces this one through the normal correction.
        internal void PredictDodge(double at, Vector2 movement, Vector2 aim)
        {
            if (Local is not PlayerFrame me || me.hp <= 0 || me.movementBlocked || me.dodging || me.dodge > .05f ||
                me.mp < PrototypeManaBalance.DodgeCost || me.held != (int)SkillId.None ||
                at - predictedDodgeAt < Math.Max(me.dodgeDuration, .2f)) return;
            if (actorPrefab == null || !actorPrefab.TryGetComponent(out ArcherController template) || template.BackstepDuration <= 0) return;
            movement = Vector2.ClampMagnitude(movement, 1);
            Vector2 direction = movement.sqrMagnitude > .01f ? movement : aim.sqrMagnitude > .0001f ? -aim.normalized : Vector2.zero;
            if (direction == Vector2.zero) return;
            predictedDodgeAt = at;
            localPrediction.StartDash(at, direction * template.BackstepDistance / template.BackstepDuration, template.BackstepDuration);
        }
        internal void SampleLocalMovement(Vector2 value)
        {
            if (Local == null) return;
            if (value != LocalMovement && NetworkSandbox.HasArgument("-pwa-movement-response-log"))
            { inputFrame = Time.frameCount; inputChangedAt = Time.realtimeSinceStartupAsDouble; inputDirection = value; responsePending = true; }
            LocalMovement = Vector2.ClampMagnitude(value, 1);
            localPrediction.SetInput(Time.unscaledTimeAsDouble, LocalMovement);
        }
        private double AcknowledgedMovement(ulong id) => movementClocks.TryGetValue(id, out var clock)
            ? clock.sent + Math.Max(0, Time.unscaledTimeAsDouble - clock.received) : 0;
        private void RecordMovementClock(ulong id, double sentAt)
        {
            if (sentAt > 0 && !double.IsNaN(sentAt) && !double.IsInfinity(sentAt))
                movementClocks[id] = (sentAt, Time.unscaledTimeAsDouble);
        }
        private Vector2 ResolveLocalMovement(Vector2 start, Vector2 delta)
            => ClientMovementCollision.Step(start, delta, movementHits);
        private Vector3 PredictedLocalPosition(PlayerFrame player)
        {
            Vector2 before = localPrediction.Position;
            localPrediction.Resolve = ResolveLocalMovement;
            // Sample input at Update, then integrate the current render frame immediately.
            Vector2 after = localPrediction.Advance(Time.unscaledTimeAsDouble + Time.unscaledDeltaTime, Time.unscaledDeltaTime);
            if (responsePending && (inputDirection == Vector2.zero || Vector2.Dot(after - before, inputDirection) > .00001f))
            {
                Debug.Log("PWA_MOVEMENT_RESPONSE frameDelta=" + (Time.frameCount - inputFrame) + " milliseconds=" +
                    ((Time.realtimeSinceStartupAsDouble - inputChangedAt) * 1000).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                    " input=" + inputDirection + " distance=" + Vector2.Distance(before, after).ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
                responsePending = false;
            }
            return new Vector3(after.x, after.y, 0);
        }
    }
    public static class ClientMovementCollision
    {
        public static Vector2 Step(Vector2 start, Vector2 delta, RaycastHit2D[] movementHits)
        {
            for (int pass = 0; pass < 2 && delta.sqrMagnitude > .0000001f; pass++)
            {
                float distance = delta.magnitude, travel = distance;
                Vector2 normal = Vector2.zero;
                int count = Physics2D.CircleCast(start, .28f, delta / distance, new ContactFilter2D().NoFilter(), movementHits, distance + .01f);
                for (int i = 0; i < count; i++)
                {
                    var hit = movementHits[i];
                    if (hit.collider == null || hit.collider.isTrigger || hit.collider.GetComponentInParent<WorldObstacle>() == null) continue;
                    if (Vector2.Dot(delta, hit.normal) >= -.00001f) continue;
                    float permitted = Mathf.Max(0, hit.distance - .005f);
                    if (permitted < travel) { travel = permitted; normal = hit.normal; }
                }
                start += delta / distance * travel;
                if (travel >= distance) break;
                delta *= 1 - travel / distance;
                delta -= normal * Vector2.Dot(delta, normal);
            }
            return start;
        }
    }
}
