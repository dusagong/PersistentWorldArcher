using System.Diagnostics;
using UnityEngine;

namespace PersistentWorld.Networking
{
    public sealed partial class NetworkGameWorld
    {
        private double profileTick, profileJson, profileZip;
        private long profileBytes, profileWire, profilePrivate;
        private void ProfileWire(int bytes, bool personal)
        { if (!Profiling) return; profileWire += bytes; if (personal) profilePrivate += bytes; }
        private int profileTicks, profileFrames;
        private float nextProfile;
        private bool? profiling;
        private bool Profiling => profiling ??= NetworkSandbox.HasArgument("-pwa-server-profile");
        private void ProfileFrame(long encode, long zip, int bytes)
        {
            if (!Profiling) return;
            profileJson += (zip - encode) * 1000d / Stopwatch.Frequency;
            profileZip += (Stopwatch.GetTimestamp() - zip) * 1000d / Stopwatch.Frequency;
            profileFrames++; profileBytes += bytes;
        }
        private void ProfileTick(long start)
        {
            if (!Profiling) return;
            profileTick += (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
            profileTicks++;
            if (Time.unscaledTime < nextProfile) return;
            nextProfile = Time.unscaledTime + 10;
            UnityEngine.Debug.Log($"PWA_SERVER_PROFILE ticks={profileTicks} frames={profileFrames} tickMs={profileTick:F2} binaryMs={profileJson:F2} gzipMs={profileZip:F2} bytes={profileBytes} wireBytes={profileWire} privateBytes={profilePrivate} managedBytes={System.GC.GetTotalMemory(false)}");
            profileTick = profileJson = profileZip = 0;
            profileTicks = profileFrames = 0; profileBytes = profileWire = profilePrivate = 0;
        }
    }
}
