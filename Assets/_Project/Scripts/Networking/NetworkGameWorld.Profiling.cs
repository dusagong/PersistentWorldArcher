using System;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace PersistentWorld.Networking
{
    // 서버 측정: 10초마다 서버 로그에 한 줄 남긴다 (로컬은 Builds/CooperativeWindows/server.log, Railway는 배포 로그).
    // 예) PWA_SERVER_PERF fps=59.8 players=3 send=2.41ms(max 5.10) find=0.62 capture=0.88 json=0.71 gzip=0.20 per-tick
    //     bytes=avg 3.1KB max 6.4KB json=avg 21KB sprites=max 214 lines=max 12 gc0=3 heap=142MB
    // - fps: 서버가 1초에 게임을 몇 번 돌렸는지 (목표 60)
    // - send: 0.1초마다 화면을 모아 보내는 데 걸린 시간 (그 안의 find·capture·json·gzip 나눔은 한 번 보낼 때 평균)
    // - bytes: 플레이어 한 명에게 한 번 보내는 압축된 크기, json: 압축 전 크기
    // - gc0: 10초 동안 가비지 정리 횟수, heap: 관리 메모리 사용량
    // 화면 연출이나 판정에는 영향이 없다. 끄려면 서버 실행 인자에 -pwa-no-perf
    public sealed partial class NetworkGameWorld
    {
        private sealed class ServerPerf
        {
            private const float Window = 10f;
            private static readonly double TickMs = 1000.0 / Stopwatch.Frequency;

            private float windowStart = -1f;
            private int updates, sends, messages, gcStart;
            private double sendMs, sendMax, findMs, captureMs, jsonMs, gzipMs;
            private long bytes, bytesMax, jsonBytes;
            private int spritesMax, linesMax, players;
            private long sendStart;

            public bool Enabled = true;
            public static long Now => Stopwatch.GetTimestamp();
            private static double Ms(long from) => (Stopwatch.GetTimestamp() - from) * TickMs;

            public void Tick()
            {
                if (!Enabled) return;
                if (windowStart < 0f) Reset();
                updates++;
                if (Time.unscaledTime - windowStart >= Window) Report();
            }

            public void BeginSend() { if (Enabled) sendStart = Now; }
            public void Find(long from) { if (Enabled) findMs += Ms(from); }
            public void Capture(long from, GameFrame frame)
            {
                if (!Enabled) return;
                captureMs += Ms(from);
                spritesMax = Mathf.Max(spritesMax, frame.sprites?.Length ?? 0);
                linesMax = Mathf.Max(linesMax, frame.lines?.Length ?? 0);
            }
            public void Json(long from, int length) { if (Enabled) { jsonMs += Ms(from); jsonBytes += length; } }
            public void Gzip(long from, int length)
            {
                if (!Enabled) return;
                gzipMs += Ms(from);
                bytes += length;
                bytesMax = Math.Max(bytesMax, length);
                messages++;
            }
            public void EndSend(int playerCount)
            {
                if (!Enabled) return;
                double ms = Ms(sendStart);
                sendMs += ms;
                sendMax = Math.Max(sendMax, ms);
                sends++;
                players = Mathf.Max(players, playerCount);
            }

            private void Report()
            {
                float seconds = Mathf.Max(.001f, Time.unscaledTime - windowStart);
                int s = Mathf.Max(1, sends), m = Mathf.Max(1, messages);
                Debug.Log($"PWA_SERVER_PERF fps={updates / seconds:0.0} players={players} " +
                          $"send={sendMs / s:0.00}ms(max {sendMax:0.00}) find={findMs / s:0.00} capture={captureMs / s:0.00} json={jsonMs / s:0.00} gzip={gzipMs / s:0.00} per-tick " +
                          $"bytes=avg {bytes / m / 1024f:0.0}KB max {bytesMax / 1024f:0.0}KB json=avg {jsonBytes / m / 1024f:0.0}KB " +
                          $"sprites=max {spritesMax} lines=max {linesMax} gc0={GC.CollectionCount(0) - gcStart} heap={GC.GetTotalMemory(false) / 1048576f:0}MB");
                Reset();
            }

            private void Reset()
            {
                windowStart = Time.unscaledTime;
                updates = sends = messages = 0;
                sendMs = sendMax = findMs = captureMs = jsonMs = gzipMs = 0;
                bytes = bytesMax = jsonBytes = 0;
                spritesMax = linesMax = players = 0;
                gcStart = GC.CollectionCount(0);
            }
        }

        private ServerPerf perf;
        private ServerPerf Perf => perf ??= new ServerPerf { Enabled = !NetworkSandbox.HasArgument("-pwa-no-perf") };

        // ---- 클라이언트 측정: 화면 정보가 얼마나 고르게 오는지, 그릴 다음 화면이 모자란(버벅임) 순간이 얼마나 되는지 ----
        // F8로 화면 왼쪽 위에 표를 켜고 끈다. 10초마다 로그에도 한 줄 (PWA_CLIENT_PERF).
        // 로그 위치: %USERPROFILE%\AppData\LocalLow\<회사>\<제품>\Player.log
        private sealed class ClientPerf
        {
            private const float Window = 10f;
            private static readonly double TickMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            private readonly System.Collections.Generic.List<float> gaps = new System.Collections.Generic.List<float>(128);
            private float windowStart = -1f, lastArrival = -1f;
            private double lastServerTime = -1;
            private int frames, rendered, starved, late;
            private float serverGapMax;
            private double decodeMs, decodeMax;
            private long bytes, bytesMax;
            public string Summary = "측정 중... (10초)";
            public bool Show;

            public static long Now => System.Diagnostics.Stopwatch.GetTimestamp();

            public void Received(long decodeStart, int size, double serverTime)
            {
                if (windowStart < 0f) Reset();
                double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - decodeStart) * TickMs;
                decodeMs += ms; decodeMax = Math.Max(decodeMax, ms);
                bytes += size; bytesMax = Math.Max(bytesMax, size);
                float now = Time.unscaledTime;
                if (lastArrival >= 0f)
                {
                    float gap = (now - lastArrival) * 1000f;
                    gaps.Add(gap);
                    if (gap > 150f) late++;
                }
                if (lastServerTime >= 0) serverGapMax = Mathf.Max(serverGapMax, (float)((serverTime - lastServerTime) * 1000.0));
                lastArrival = now; lastServerTime = serverTime;
                frames++;
            }

            // 그릴 시각이 이미 가장 최신 화면에 닿아 더 이을 화면이 없으면 '모자람' (그 순간 다른 캐릭터·내 캐릭터가 멈칫한다)
            public void Rendered(bool isStarved)
            {
                if (windowStart < 0f) Reset();
                rendered++;
                if (isStarved) starved++;
                if (Time.unscaledTime - windowStart >= Window) Report();
            }

            private void Report()
            {
                float seconds = Mathf.Max(.001f, Time.unscaledTime - windowStart);
                gaps.Sort();
                float avg = 0f; foreach (float g in gaps) avg += g;
                avg = gaps.Count > 0 ? avg / gaps.Count : 0f;
                float p95 = gaps.Count > 0 ? gaps[Mathf.Min(gaps.Count - 1, (int)(gaps.Count * .95f))] : 0f;
                float max = gaps.Count > 0 ? gaps[gaps.Count - 1] : 0f;
                int f = Mathf.Max(1, frames);
                Summary = $"화면 수신 {frames / seconds:0.0}/초 (목표 10)\n" +
                          $"도착 간격 평균 {avg:0}ms  95% {p95:0}ms  최대 {max:0}ms\n" +
                          $"150ms 넘게 늦은 횟수 {late}회 / 서버 보낸 간격 최대 {serverGapMax:0}ms\n" +
                          $"그릴 화면 모자람 {starved * 100f / Mathf.Max(1, rendered):0.0}% (클라 fps {rendered / seconds:0})\n" +
                          $"크기 평균 {bytes / f / 1024f:0.0}KB 최대 {bytesMax / 1024f:0.0}KB  풀기 평균 {decodeMs / f:0.0}ms 최대 {decodeMax:0.0}ms";
                Debug.Log("PWA_CLIENT_PERF " + Summary.Replace("\n", " | "));
                Reset();
            }

            private void Reset()
            {
                windowStart = Time.unscaledTime;
                gaps.Clear();
                frames = rendered = starved = late = 0;
                serverGapMax = 0f;
                decodeMs = decodeMax = 0;
                bytes = bytesMax = 0;
            }
        }

        private ClientPerf clientPerf;
        private ClientPerf ClientStats => clientPerf ??= new ClientPerf();

        private void OnGUI()
        {
            if (manager == null || manager.IsServer || Application.isBatchMode) return;
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.F8) { ClientStats.Show = !ClientStats.Show; Event.current.Use(); }
            if (!ClientStats.Show) return;
            GUI.depth = -100;
            var style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13, richText = false };
            style.normal.textColor = Color.white;
            GUI.Box(new Rect(8, 8, 440, 104), "네트워크 측정 (F8)\n" + ClientStats.Summary, style);
        }
    }
}
