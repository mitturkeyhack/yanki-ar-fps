using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using Yanki.Core;
using Yanki.AR;

namespace Yanki.Network
{
    /// <summary>
    /// Bilgisayar/sunucu bile gerektirmeyen, sıfır-IP kurulumlu Yerel Wi-Fi Çok Oyunculu Ağ Katmanı!
    /// - Aynı Wi-Fi'deki telefonlar UDP Broadcast (Port 47777) ile birbirini otomatik keşfeder.
    /// - Oda koduna göre (ör. ODA 4826) eşleşen cihazlar saniyede 30 kez 6DoF AR konum/yön
    ///   ve anlık vuruş/skor paketlerini <10ms gecikmeyle paylaşır.
    /// </summary>
    public class WiFiArenaTransport : MonoBehaviour
    {
        [Header("Wi-Fi LAN Ayarları")]
        public int udpPort = 47777;
        public float poseSendRateHz = 30f;

        private UdpClient _udp;
        private Thread _recvThread;
        private volatile bool _running;
        private float _nextPoseSend;
        private readonly ConcurrentQueue<string> _incoming = new();

        [Serializable]
        private struct NetEnvelope
        {
            public string kind; // "POSE" | "HIT" | "SCORE"
            public string room;
            public PlayerNetState pose;
            public HitEvent hit;
            public int blueScore;
            public int orangeScore;
        }

        private void OnEnable() => StartLanListening();
        private void OnDisable() => StopLan();

        public void StartLanListening()
        {
            StopLan();
            try
            {
                _udp = new UdpClient();
                _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                _udp.Client.Bind(new IPEndPoint(IPAddress.Any, udpPort));
                _udp.EnableBroadcast = true;

                _running = true;
                _recvThread = new Thread(ReceiveLoop) { IsBackground = true };
                _recvThread.Start();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[YANKI Wi-Fi] UDP başlatılamadı: {ex.Message}");
            }
        }

        public void StopLan()
        {
            _running = false;
            try { _udp?.Close(); } catch { }
            _udp = null;
        }

        private void ReceiveLoop()
        {
            IPEndPoint ep = new IPEndPoint(IPAddress.Any, 0);
            while (_running && _udp != null)
            {
                try
                {
                    byte[] data = _udp.Receive(ref ep);
                    string json = Encoding.UTF8.GetString(data);
                    _incoming.Enqueue(json);
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void Update()
        {
            // Gelen paketleri ana Unity thread'inde işle
            while (_incoming.TryDequeue(out string json))
            {
                ProcessEnvelope(json);
            }

            // 30 Hz kalibre edilmiş 6DoF AR poz yayını
            if (_running && MatchManager.Instance != null && ARCombatRig.Instance != null)
            {
                if (Time.unscaledTime >= _nextPoseSend)
                {
                    _nextPoseSend = Time.unscaledTime + (1f / Mathf.Max(5f, poseSendRateHz));
                    BroadcastLocalPose();
                }
            }
        }

        private void BroadcastLocalPose()
        {
            var mm = MatchManager.Instance;
            var rig = ARCombatRig.Instance;
            var env = new NetEnvelope
            {
                kind = "POSE",
                room = mm.roomCode,
                pose = new PlayerNetState
                {
                    playerId = mm.localPlayerId,
                    playerName = mm.localPlayerName,
                    team = mm.localTeam,
                    worldPosition = rig.LocalCameraToArenaPosition(),
                    worldRotation = rig.LocalCameraToArenaRotation(),
                    health = mm.localHealth,
                    isAlive = mm.localHealth > 0f
                }
            };
            SendBroadcast(env);
        }

        public void SendHitEvent(HitEvent hit)
        {
            if (MatchManager.Instance == null) return;
            SendBroadcast(new NetEnvelope
            {
                kind = "HIT",
                room = MatchManager.Instance.roomCode,
                hit = hit
            });
        }

        public void BroadcastScores(int blue, int orange)
        {
            if (MatchManager.Instance == null) return;
            SendBroadcast(new NetEnvelope
            {
                kind = "SCORE",
                room = MatchManager.Instance.roomCode,
                blueScore = blue,
                orangeScore = orange
            });
        }

        private void SendBroadcast(NetEnvelope env)
        {
            if (_udp == null || !_running) return;
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(env));
                _udp.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, udpPort));
            }
            catch { }
        }

        private void ProcessEnvelope(string json)
        {
            if (MatchManager.Instance == null) return;
            NetEnvelope env;
            try { env = JsonUtility.FromJson<NetEnvelope>(json); }
            catch { return; }

            if (env.room != MatchManager.Instance.roomCode) return;

            switch (env.kind)
            {
                case "POSE":
                    MatchManager.Instance.UpsertRemotePlayer(env.pose);
                    break;
                case "HIT":
                    MatchManager.Instance.ApplyIncomingHit(env.hit);
                    break;
                case "SCORE":
                    MatchManager.Instance.SyncScores(env.blueScore, env.orangeScore);
                    break;
            }
        }
    }
}
