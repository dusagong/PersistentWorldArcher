using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using PersistentWorld.Combat;
using PersistentWorld.Player;
using UnityEngine;

namespace PersistentWorld.Networking
{
    // Explicit local server test flag only; no production command/RPC exposes these actions.
    public sealed class ProjectileInputProbe : MonoBehaviour
    {
        private NetworkGameWorld world;
        private ArcherController actor;
        private ulong id;
        private bool started;
        private int checks;
        private float deadline;
        private void Start() { world = GetComponent<NetworkGameWorld>(); deadline = Time.realtimeSinceStartup + 50; }
        private void Update()
        {
            if (Time.realtimeSinceStartup > deadline) { Debug.LogError("PWA_PROJECTILE_INPUT_TIMEOUT"); Application.Quit(1); }
            if (started || world.Actors.Count == 0) return;
            started = true; id = world.Actors.Keys.First(); actor = world.Actors[id]; StartCoroutine(Run());
        }
        private void Check(bool condition, string name)
        {
            if (!condition) { Debug.LogError("PWA_PROJECTILE_INPUT_FAILED " + name); Application.Quit(1); throw new InvalidOperationException(name); }
            checks++; Debug.Log("PWA_PROJECTILE_CHECK " + name);
        }
        private static Projectile Arrow() => UnityEngine.Object.FindObjectsByType<Projectile>(FindObjectsSortMode.None).FirstOrDefault(p => p.IsBasicAttack);
        private void ResetActor()
        {
            actor.SetMenuOpen(false); actor.ResetPractice();
            foreach (var shot in UnityEngine.Object.FindObjectsByType<Projectile>(FindObjectsSortMode.None)) Destroy(shot.gameObject);
            world.Teleport(id, GameArea.Town, new Vector2(-50, -50)); actor.SetAim(Vector2.right);
        }
        private bool Captured(Projectile shot)
        {
            var renderer = shot.GetComponentsInChildren<SpriteRenderer>().FirstOrDefault(r => r.enabled);
            if (renderer == null) return false;
            var capture = typeof(NetworkGameWorld).GetMethod("Capture", BindingFlags.Instance | BindingFlags.NonPublic);
            var frame = (GameFrame)capture.Invoke(world, new object[] { GameArea.Town, NetworkVisualRegistry.Sprites(), NetworkVisualRegistry.Lines() });
            return frame.sprites.Any(v => v.id == renderer.GetInstanceID());
        }
        private IEnumerator Run()
        {
            yield return new WaitForSeconds(.2f);
            foreach (string action in new[] { "movement", "dodge", "skill", "menu" })
            {
                ResetActor(); yield return new WaitForSeconds(.05f);
                Check(actor.TryBasicAttack(), "start basic " + action);
                yield return new WaitForSeconds(.23f);
                var shot = Arrow(); Check(shot != null, "launched before " + action);
                Vector3 before = shot.transform.position;
                if (action == "movement") world.Input(id, Vector2.up, Vector2.right, actor.transform.position, 0);
                if (action == "dodge") world.Input(id, Vector2.zero, Vector2.right, actor.transform.position, 4);
                if (action == "skill") world.Input(id, Vector2.zero, Vector2.right, actor.transform.position, 8);
                if (action == "menu") world.Command(id, PartyCommand.Menu, 0, 1, 0);
                yield return new WaitForSeconds(.12f);
                Check(shot != null && Captured(shot), "flight and snapshot survive " + action);
                Check(Vector3.Distance(before, shot.transform.position) > .5f, "flight advances after " + action);
            }
            foreach (string action in new[] { "movement", "dodge", "skill", "menu" })
            {
                ResetActor(); yield return new WaitForSeconds(.1f);
                Check(actor.TryBasicAttack(), "start basic before early " + action);
                yield return new WaitForSeconds(.05f);
                if (action == "movement") world.Input(id, Vector2.up, Vector2.right, actor.transform.position, 0);
                if (action == "dodge") Check(actor.TryBackstep(), "dodge during release delay");
                if (action == "skill") world.Input(id, Vector2.zero, Vector2.right, actor.transform.position, 8);
                if (action == "menu") world.Command(id, PartyCommand.Menu, 0, 1, 0);
                yield return new WaitForSeconds(.25f);
                Check(Arrow() != null && Captured(Arrow()), "accepted attack releases after early " + action);
            }
            ResetActor(); yield return new WaitForSeconds(.1f);
            var skills = actor.GetComponent<PlayerSkills>();
            Check(skills.TrySpecial(), "enable double-shot buff");
            Check(actor.TryBasicAttack(), "start doubled attack");
            yield return new WaitForSeconds(.21f);
            Check(actor.TryBackstep(), "dodge between buff shots");
            yield return new WaitForSeconds(.14f);
            var doubled = UnityEngine.Object.FindObjectsByType<Projectile>(FindObjectsSortMode.None).Where(p => p.IsBasicAttack).ToArray();
            Check(doubled.Length == 2 && doubled.All(Captured), "both buff arrows survive dodge");
            ResetActor(); yield return new WaitForSeconds(.1f);
            Check(actor.TryBasicAttack(), "start basic before death");
            actor.Health.KeepOnDeath();
            Check(actor.Health.TryDamage(100000, Faction.Enemy), "kill owner before release");
            yield return new WaitForSeconds(.3f);
            Check(Arrow() == null, "death cancels pending arrows");
            Debug.Log("PWA_PROJECTILE_INPUT_OK checks=" + checks); Application.Quit(0);
        }
    }
}
