using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Yanki.Core;
using Yanki.Network;
using Yanki.Vision;

namespace Yanki.AR
{
    /// <summary>
    /// 3 Katmanlı Hibrit Hedef Kilidi & Kafa Üstü Kod/İşaretçi HUD'u:
    /// - HybridVisionFusion'dan gelen (YOLO + ArUco Yaka Kodu + 30Hz Wi-Fi AR Pose) hedeflerinin
    ///   kafasının üstüne anlık [KOD] İsim · Mesafe · ◇ · Can Barı yerleştirir.
    /// - Ateş anında ekran merkezindeki nişangahı önce piksel-hassas YOLO/ArUco Kafa ve Gövde
    ///   kutularıyla, ardından 3D AR kapsülleri ve LiDAR derinlik oklüzyonuyla doğrular.
    /// </summary>
    public class TargetTrackerHUD : MonoBehaviour
    {
        [Header("Referanslar")]
        public Camera arCamera;
        public HybridVisionFusion visionFusion;
        public RectTransform markerContainer;
        public GameObject markerPrefab; // Üstte: [◇] [KOD İsim · 14m] [Can Barı]
        public WiFiArenaTransport networkTransport;

        public event Action<bool, float, string> OnHitConfirmed; // (isHeadshot, damage, victimDisplay)

        private readonly Dictionary<string, RectTransform> _markers = new();
        private readonly HashSet<string> _seenThisFrame = new();

        private void LateUpdate()
        {
            if (visionFusion == null || markerContainer == null || markerPrefab == null) return;

            _seenThisFrame.Clear();
            var targets = visionFusion.FusedTargets;

            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                if (t.occludedByWall) continue;

                _seenThisFrame.Add(t.targetKey);
                Vector2 markerVp = new Vector2(t.headViewportPos.x, Mathf.Clamp01(t.headViewportPos.y + t.headViewportRadius + 0.045f));
                UpdateMarkerUI(t, markerVp);
            }

            foreach (var kv in _markers)
            {
                if (!_seenThisFrame.Contains(kv.Key))
                    kv.Value.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Ateş anında tüm saçmalar için YOLO+ArUco+AR birleşik kafa (2.2x) ve gövde (1.0x)
        /// vuruş testini çalıştırır ve Wi-Fi üzerinden anında hasar gönderir.
        /// </summary>
        public void EvaluateShot(WeaponConfig weapon, float spreadDeg)
        {
            if (visionFusion == null || MatchManager.Instance == null) return;

            var targets = visionFusion.FusedTargets;
            int pellets = Mathf.Max(1, weapon.pelletsPerShot);
            float spreadVp = spreadDeg * 0.0085f;

            for (int p = 0; p < pellets; p++)
            {
                Vector2 aimVp = new Vector2(0.5f, 0.5f) + UnityEngine.Random.insideUnitCircle * spreadVp;
                int bestIdx = -1;
                float bestDist = weapon.effectiveRangeMeters;
                bool bestHead = false;

                for (int i = 0; i < targets.Count; i++)
                {
                    var t = targets[i];
                    if (t.occludedByWall || t.team == MatchManager.Instance.localTeam) continue;
                    if (t.distanceMeters > bestDist) continue;

                    // 1) Kafa Kutusu (Headshot 2.2x)
                    if (Vector2.Distance(aimVp, t.headViewportPos) <= t.headViewportRadius * 1.15f)
                    {
                        bestDist = t.distanceMeters;
                        bestIdx = i;
                        bestHead = true;
                    }
                    // 2) Gövde Kutusu (Bodyshot 1.0x)
                    else if (t.bodyViewportRect.Contains(aimVp))
                    {
                        bestDist = t.distanceMeters;
                        bestIdx = i;
                        bestHead = false;
                    }
                }

                if (bestIdx >= 0)
                {
                    var victim = targets[bestIdx];
                    float perPellet = weapon.baseDamage / pellets;
                    float finalDmg = perPellet * (bestHead ? weapon.headshotMultiplier : 1.0f);

                    var hit = new HitEvent
                    {
                        attackerId = MatchManager.Instance.localPlayerId,
                        attackerName = MatchManager.Instance.localPlayerName,
                        victimId = victim.targetKey,
                        weaponName = weapon.displayName,
                        damage = finalDmg,
                        isHeadshot = bestHead,
                        hitWorldPoint = arCamera != null ? arCamera.transform.position + arCamera.transform.forward * victim.distanceMeters : Vector3.zero
                    };

                    networkTransport?.SendHitEvent(hit);
                    OnHitConfirmed?.Invoke(bestHead, finalDmg, victim.displayCode);
                }
            }
        }

        private void UpdateMarkerUI(FusedTarget t, Vector2 vp)
        {
            if (!_markers.TryGetValue(t.targetKey, out RectTransform rt))
            {
                var go = Instantiate(markerPrefab, markerContainer);
                rt = go.GetComponent<RectTransform>();
                _markers[t.targetKey] = rt;
            }

            rt.gameObject.SetActive(true);
            rt.anchorMin = rt.anchorMax = vp;
            rt.anchoredPosition = Vector2.zero;

            var label = rt.GetComponentInChildren<TMP_Text>();
            if (label != null)
            {
                string badge = t.source == TargetLockSource.YoloPlusArUcoLock ? "◉ " :
                               t.source == TargetLockSource.YoloPlusSpatial ? "◈ " : "◇ ";
                label.text = $"{badge}{t.displayCode} · {t.distanceMeters:F0}m";
                label.color = t.team == TeamSide.Blue
                    ? new Color(0.22f, 0.74f, 0.97f)
                    : new Color(0.98f, 0.57f, 0.24f);
            }

            var hpImg = rt.Find("HPFill")?.GetComponent<Image>();
            if (hpImg != null) hpImg.fillAmount = Mathf.Clamp01(t.health / 100f);
        }
    }
}
