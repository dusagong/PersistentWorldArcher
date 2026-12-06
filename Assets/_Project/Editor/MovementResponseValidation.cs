using System;
using PersistentWorld.Networking;
using UnityEngine;

namespace PersistentWorld.Editor
{
    public static class MovementResponseValidation
    {
        private static int checks;
        private static void Check(bool value, string label)
        { if (!value) throw new InvalidOperationException("MOVEMENT_RESPONSE_FAILED " + label); checks++; }
        private static bool Near(Vector2 a, Vector2 b) => Vector2.Distance(a, b) < .001f;
        private static LocalMovementPrediction Fresh()
        {
            var prediction = new LocalMovementPrediction();
            prediction.Observe(Vector2.zero, 1, 4, false, 0, 1);
            return prediction;
        }
        public static void Run()
        {
            checks = 0;
            var p = Fresh();
            p.SetInput(1, Vector2.right);
            Check(Near(p.Advance(1.016, .016f), new Vector2(.064f, 0)), "first render frame moves without server roundtrip");
            p.SetInput(1.016, Vector2.zero);
            Check(Near(p.Advance(1.032, .016f), new Vector2(.064f, 0)), "key release stops in first render frame");
            p.Observe(new Vector2(.04f, 0), 1.01, 4, false, 0, 1.032);
            Check(Near(p.Advance(1.032, 0), new Vector2(.064f, 0)), "acknowledgement replays only unconfirmed input without double movement");
            p.SetInput(1.032, Vector2.left);
            Check(Near(p.Advance(1.048, .016f), Vector2.zero), "direction reversal has no buffered old direction");
            p = Fresh(); p.SetInput(1, Vector2.one);
            Check(Mathf.Abs(p.Advance(1.016, .016f).magnitude - .064f) < .001f, "diagonal movement is normalized");
            Vector2 frozen = p.Position;
            Check(Near(p.Advance(2, .016f), frozen) && Near(p.Advance(5, .016f), frozen), "stale connection never extrapolates indefinitely");
            p.Observe(new Vector2(20, 30), 5, 4, false, 2, 5);
            Check(Near(p.Advance(5.016, .016f), new Vector2(20, 30)), "area transfer drops old prediction history");
            p.SetInput(5.02, Vector2.right);
            p.Observe(new Vector2(20, 30), 5.02, 4, true, 2, 5.02);
            Check(Near(p.Advance(5.2, .016f), new Vector2(20, 30)), "server movement lock overrides held input");
            p.Observe(new Vector2(20, 30), 5.2, 4, false, 2, 5.2); p.SetInput(5.2, Vector2.up);
            Check(p.Advance(5.216, .016f).y > 30, "movement resumes on unlock");
            p.Reset(); Check(!p.Ready && p.Input == Vector2.zero, "disconnect clears movement state");
            p = Fresh(); p.Resolve = (position, delta) => new Vector2(Mathf.Min(.1f, position.x + delta.x), position.y + delta.y);
            p.SetInput(1, Vector2.right);
            Check(Mathf.Abs(p.Advance(1.2, .016f).x - .1f) < .001f, "replay honors collision resolver");
            p = Fresh(); p.SetInput(1, Vector2.right); p.Advance(1.1, .016f);
            p.Observe(new Vector2(.2f, 0), 1.1, 4, false, 0, 1.1);
            Check(Near(p.Advance(1.1, 0), new Vector2(.4f, 0)), "small reconciliation preserves visual continuity");
            Check(p.Advance(1.12, .02f).x < .6f, "correction decays instead of persistent drift");
            p = Fresh(); p.SetInput(1, Vector2.right); p.StartDash(1.1, Vector2.right * 12.5f, .16);
            Check(Near(p.Advance(1.18, .016f), new Vector2(1.4f, 0)), "predicted dodge moves on screen before the server answers");
            Check(Near(p.Advance(1.26, .016f), new Vector2(2.4f, 0)), "predicted dodge covers its full distance, then walking resumes");
            p.Observe(new Vector2(1.4f, 0), 1.2, 4, true, true, 0, 1.4);
            Check(!p.Locked && Mathf.Abs(p.Advance(1.4, 0).x - 2.4f) < .01f, "server-confirmed predicted dodge is not treated as a lock or snapped back");
            p = Fresh(); p.Observe(Vector2.zero, 1.1, 4, true, true, 0, 1.1);
            Check(p.Locked, "an unpredicted server dodge still uses the server position");
            var wall = new GameObject("Prediction wall validation");
            try
            {
                wall.transform.position = new Vector3(1.5f, 0);
                wall.AddComponent<PersistentWorld.Combat.WorldObstacle>();
                wall.AddComponent<BoxCollider2D>().size = new Vector2(1, 10);
                Physics2D.SyncTransforms();
                var hits = new RaycastHit2D[64];
                Vector2 stopped = ClientMovementCollision.Step(Vector2.zero, Vector2.right * 2, hits);
                Check(stopped.x > .6f && stopped.x < .73f, "real Physics2D circle sweep stops before wall");
                Vector2 slide = ClientMovementCollision.Step(new Vector2(.71f, 0), new Vector2(.2f, .4f), hits);
                Check(slide.x < .73f && slide.y > .35f, "prediction slides along wall");
                Check(ClientMovementCollision.Step(stopped, Vector2.left * .2f, hits).x < stopped.x - .19f, "moving away from wall is not blocked");
            }
            finally { UnityEngine.Object.DestroyImmediate(wall); }
            NetworkFrameCodegen.Validate();
            Debug.Log("PWA_MOVEMENT_RESPONSE_VALIDATION_OK checks=" + checks);
        }
        public static void BuildReview()
        {
            Run(); NetworkReworkValidation.Run(); SteamCharacterArtValidation.Run();
            QuestValidation.BuildReview();
        }
    }
}
