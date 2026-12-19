using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yanki.Core
{
    public enum TeamSide
    {
        Blue = 0,   // MAVİ TAKIM
        Orange = 1  // TURUNCU TAKIM
    }

    [Serializable]
    public struct PlayerNetState
    {
        public string playerId;
        public string playerName;
        public TeamSide team;
        public Vector3 worldPosition;   // Kalibre edilmiş paylaşılan AR uzayındaki konum
        public Quaternion worldRotation;
        public float health;
        public string activeWeaponId;
        public bool isAlive;
        public float lastPacketTime;
    }

    [Serializable]
    public struct HitEvent
    {
        public string attackerId;
        public string attackerName;
        public string victimId;
        public string weaponName;
        public float damage;
        public bool isHeadshot;
        public Vector3 hitWorldPoint;
    }

    /// <summary>
    /// 4v4 Takım Çatışması maç durumu, skorlar, yeniden doğma ve oyuncu listesi.
    /// </summary>
    public class MatchManager : MonoBehaviour
    {
        public static MatchManager Instance { get; private set; }

        [Header("Maç Ayarları")]
        public string roomCode = "4826";
        public int targetScore = 30;
        public float matchDurationSeconds = 240f;
        public float respawnDelaySeconds = 3.0f;

        [Header("Yerel Oyuncu")]
        public string localPlayerId;
        public string localPlayerName = "Efe";
        public TeamSide localTeam = TeamSide.Blue;
        public float localHealth = 100f;

        public int BlueScore { get; private set; }
        public int OrangeScore { get; private set; }
        public float RemainingTime { get; private set; }
        public bool MatchRunning { get; private set; }

        public readonly Dictionary<string, PlayerNetState> RemotePlayers = new();

        public event Action OnScoresChanged;
        public event Action<float, string, bool> OnLocalDamaged;
        public event Action<string, TeamSide> OnKillFeed;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            localPlayerId = SystemInfo.deviceUniqueIdentifier.Substring(0, 8);
            RemainingTime = matchDurationSeconds;
        }

        private void Update()
        {
            if (!MatchRunning) return;
            RemainingTime = Mathf.Max(0f, RemainingTime - Time.deltaTime);
            if (RemainingTime <= 0f)
            {
                MatchRunning = false;
                OnScoresChanged?.Invoke();
            }
        }

        public void StartMatch()
        {
            BlueScore = 0;
            OrangeScore = 0;
            localHealth = 100f;
            RemainingTime = matchDurationSeconds;
            MatchRunning = true;
            OnScoresChanged?.Invoke();
        }

        public void UpsertRemotePlayer(PlayerNetState state)
        {
            if (state.playerId == localPlayerId) return;
            state.lastPacketTime = Time.unscaledTime;
            RemotePlayers[state.playerId] = state;
        }

        public void ApplyIncomingHit(HitEvent hit)
        {
            if (hit.victimId != localPlayerId || localHealth <= 0f) return;

            localHealth = Mathf.Max(0f, localHealth - hit.damage);
            OnLocalDamaged?.Invoke(hit.damage, hit.attackerName, hit.isHeadshot);

            if (localHealth <= 0f)
            {
                OnKillFeed?.Invoke($"{hit.attackerName} [{hit.weaponName}] ✕ {localPlayerName}",
                    localTeam == TeamSide.Blue ? TeamSide.Orange : TeamSide.Blue);
                Invoke(nameof(RespawnLocalPlayer), respawnDelaySeconds);
            }
        }

        public void SyncScores(int blue, int orange)
        {
            BlueScore = blue;
            OrangeScore = orange;
            OnScoresChanged?.Invoke();
        }

        public void RegisterLocalKill(string victimName, string weaponName, bool headshot)
        {
            if (localTeam == TeamSide.Blue) BlueScore++;
            else OrangeScore++;

            string tag = headshot ? " (KRİTİK)" : "";
            OnKillFeed?.Invoke($"{localPlayerName} [{weaponName}] ✕ {victimName}{tag}", localTeam);
            OnScoresChanged?.Invoke();
        }

        private void RespawnLocalPlayer()
        {
            localHealth = 100f;
            OnScoresChanged?.Invoke();
        }
    }
}
