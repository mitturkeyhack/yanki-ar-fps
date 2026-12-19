using System;
using System.Collections.Generic;
using UnityEngine;
using Yanki.Core;
using Yanki.AR;

namespace Yanki.Vision
{
    public enum TargetLockSource
    {
        SpatialWiFiOnly,   // Uzak mesafe: 30 Hz Wi-Fi 6DoF AR Konumu
        YoloPlusSpatial,   // Orta mesafe: YOLO İnsan/Kafa Kutusu + Wi-Fi Takım Kimliği
        YoloPlusArUcoLock  // Yakın/Orta mesafe: YOLO Kafa + ArUco Yaka Kodu (%100 Kesin Kilit!)
    }

    [Serializable]
    public struct FusedTarget
    {
        public string targetKey;           // Oyuncu ID veya ArUco Callsign ("T01")
        public string displayCode;         // Kafa üstünde görünen kod: "[T01] Arda"
        public TeamSide team;
        public float health;
        public float distanceMeters;
        public Vector2 headViewportPos;    // Kafa merkezi [0..1]
        public float headViewportRadius;   // Headshot yarıçapı
        public Rect bodyViewportRect;      // Gövde vuruş kutusu [0..1]
        public TargetLockSource source;
        public bool occludedByWall;
    }

    /// <summary>
    /// YANKI 3 Katmanlı Hibrit Füzyon Motoru:
    ///   1) On-Device YOLO / MediaPipe (İnsan & Kafa Kutusu)
    ///   2) Saf C# ArUco 4x4 Yaka Kodu (M01..M20 Mavi, T01..T20 Turuncu, CAL-40 Kalibrasyon)
    ///   3) 30 Hz Wi-Fi 6DoF AR Pose + LiDAR/Derinlik Duvar Oklüzyonu.
    /// </summary>
    public class HybridVisionFusion : MonoBehaviour
    {
        [Header("Sensör Bileşenleri")]
        public Camera arCamera;
        public YoloPersonDetector yoloDetector;
        public ArUcoCollarTagDetector arucoDetector;

        [Header("Füzyon Ayarları")]
        public bool autoCalibrateOnCal40 = true;

        public IReadOnlyList<FusedTarget> FusedTargets => _fused;
        private readonly List<FusedTarget> _fused = new();
        private float _lastAutoCalTime = -10f;

        private void Awake()
        {
            if (arCamera == null) arCamera = Camera.main;
        }

        private void LateUpdate()
        {
            _fused.Clear();
            if (arCamera == null) return;

            var tags = arucoDetector != null ? arucoDetector.DetectedTags : null;
            var persons = yoloDetector != null ? yoloDetector.LatestPersons : null;

            bool hasEnvDepth = ARCombatRig.Instance != null &&
                               ARCombatRig.Instance.TryGetCenterEnvironmentDepthMeters(out float wallDepth);

            // 1) Arena Kalibrasyon Kodu (CAL-40) görüldüyse ortak AR eksenini otomatik sıfırla
            if (autoCalibrateOnCal40 && tags != null && Time.unscaledTime - _lastAutoCalTime > 5f)
            {
                for (int i = 0; i < tags.Count; i++)
                {
                    if (tags[i].role == ArUcoTagRole.ArenaCalibration)
                    {
                        ARCombatRig.Instance?.CalibrateSharedOrigin(false, tags[i].estimatedMeters);
                        _lastAutoCalTime = Time.unscaledTime;
                        break;
                    }
                }
            }

            // 2) Önce ArUco Yaka Kodlarını YOLO İnsan Kutularıyla eşleştir (%100 kesin kimlik kilidi!)
            var usedTagIds = new HashSet<int>();
            if (persons != null)
            {
                for (int i = 0; i < persons.Count; i++)
                {
                    var p = persons[i];
                    int bestTagIdx = -1;
                    float bestDist = 0.22f;

                    if (tags != null)
                    {
                        for (int t = 0; t < tags.Count; t++)
                        {
                            if (tags[t].role == ArUcoTagRole.ArenaCalibration) continue;
                            // Yaka kodu YOLO insan kutusunun içinde veya yakınına denk geliyor mu?
                            bool inside = p.viewportRect.Contains(tags[t].viewportCenter);
                            float d = Vector2.Distance(p.collarCenter, tags[t].viewportCenter);
                            if ((inside || d < bestDist) && d < bestDist)
                            {
                                bestDist = d;
                                bestTagIdx = t;
                            }
                        }
                    }

                    if (bestTagIdx >= 0)
                    {
                        var tag = tags[bestTagIdx];
                        usedTagIds.Add(tag.tagId);
                        _fused.Add(new FusedTarget
                        {
                            targetKey = tag.callsign,
                            displayCode = $"[{tag.callsign}] {(tag.team == TeamSide.Blue ? "MAVİ" : "TURUNCU")}",
                            team = tag.team,
                            health = 100f,
                            distanceMeters = tag.estimatedMeters,
                            headViewportPos = p.headViewportCenter,
                            headViewportRadius = p.headViewportRadius,
                            bodyViewportRect = p.viewportRect,
                            source = TargetLockSource.YoloPlusArUcoLock,
                            occludedByWall = false
                        });
                    }
                }
            }

            // 3) YOLO çalışmıyorsa veya sadece ArUco yaka kodu okundysa direkt yaka kodundan kafa tahmin et!
            if (tags != null)
            {
                for (int t = 0; t < tags.Count; t++)
                {
                    var tag = tags[t];
                    if (tag.role == ArUcoTagRole.ArenaCalibration || usedTagIds.Contains(tag.tagId)) continue;

                    // Yaka göğüs hizasında olduğu için kafa yaklaşık 2.2x etiket boyutu yukarıdadır
                    Vector2 headVp = new Vector2(tag.viewportCenter.x, Mathf.Clamp01(tag.viewportCenter.y + tag.viewportSize * 1.9f));
                    float bw = Mathf.Clamp(tag.viewportSize * 3.8f, 0.08f, 0.45f);
                    float bh = Mathf.Clamp(tag.viewportSize * 7.5f, 0.16f, 0.78f);
                    Rect bodyRect = new Rect(tag.viewportCenter.x - bw * 0.5f, tag.viewportCenter.y - bh * 0.65f, bw, bh);

                    _fused.Add(new FusedTarget
                    {
                        targetKey = tag.callsign,
                        displayCode = $"[{tag.callsign}] {(tag.team == TeamSide.Blue ? "MAVİ" : "TURUNCU")}",
                        team = tag.team,
                        health = 100f,
                        distanceMeters = tag.estimatedMeters,
                        headViewportPos = headVp,
                        headViewportRadius = Mathf.Clamp(tag.viewportSize * 0.95f, 0.022f, 0.09f),
                        bodyViewportRect = bodyRect,
                        source = TargetLockSource.YoloPlusArUcoLock,
                        occludedByWall = false
                    });
                }
            }

            // 4) Uzak mesafe: Wi-Fi 30 Hz 6DoF AR oyuncularını ekle (ve yakın YOLO kutusuyla birleştir)
            if (MatchManager.Instance != null && ARCombatRig.Instance != null)
            {
                foreach (var kv in MatchManager.Instance.RemotePlayers)
                {
                    var rp = kv.Value;
                    if (!rp.isAlive || Time.unscaledTime - rp.lastPacketTime > 4.0f) continue;

                    Vector3 worldHead = ARCombatRig.Instance.ArenaToWorldPosition(rp.worldPosition);
                    Vector3 vp = arCamera.WorldToViewportPoint(worldHead);
                    if (vp.z < 0.35f || vp.x < 0.01f || vp.x > 0.99f || vp.y < 0.01f || vp.y > 0.99f) continue;

                    bool wallBlocked = hasEnvDepth && (vp.z > wallDepth + 0.45f) &&
                                       Mathf.Abs(vp.x - 0.5f) < 0.18f && Mathf.Abs(vp.y - 0.5f) < 0.18f;

                    // Eğer bu ekran konumunda zaten ArUco kilidi varsa ismini ve canını zenginleştirip atla
                    bool merged = false;
                    for (int f = 0; f < _fused.Count; f++)
                    {
                        if (Vector2.Distance(_fused[f].headViewportPos, new Vector2(vp.x, vp.y)) < 0.16f)
                        {
                            var upd = _fused[f];
                            upd.targetKey = rp.playerId;
                            upd.displayCode = $"[{rp.playerId.Substring(0, 4).ToUpperInvariant()}] {rp.playerName}";
                            upd.health = rp.health;
                            upd.team = rp.team;
                            _fused[f] = upd;
                            merged = true;
                            break;
                        }
                    }
                    if (merged) continue;

                    // Yakındaki eşleşmemiş YOLO insan kutusu varsa onun hassas kafa/vücut kutusunu kullan
                    TargetLockSource src = TargetLockSource.SpatialWiFiOnly;
                    Vector2 headPos = new Vector2(vp.x, vp.y);
                    float headRad = Mathf.Clamp(0.24f / Mathf.Max(1f, vp.z), 0.016f, 0.09f);
                    Rect bodyRect = new Rect(vp.x - headRad * 1.6f, vp.y - headRad * 5.2f, headRad * 3.2f, headRad * 5.6f);

                    if (persons != null)
                    {
                        for (int i = 0; i < persons.Count; i++)
                        {
                            if (Vector2.Distance(persons[i].headViewportCenter, headPos) < 0.14f)
                            {
                                headPos = persons[i].headViewportCenter;
                                headRad = persons[i].headViewportRadius;
                                bodyRect = persons[i].viewportRect;
                                src = TargetLockSource.YoloPlusSpatial;
                                break;
                            }
                        }
                    }

                    string code = rp.playerId.Length >= 4 ? rp.playerId.Substring(0, 4).ToUpperInvariant() : rp.playerId;
                    _fused.Add(new FusedTarget
                    {
                        targetKey = rp.playerId,
                        displayCode = $"[{code}] {rp.playerName}",
                        team = rp.team,
                        health = rp.health,
                        distanceMeters = vp.z,
                        headViewportPos = headPos,
                        headViewportRadius = headRad,
                        bodyViewportRect = bodyRect,
                        source = src,
                        occludedByWall = wallBlocked
                    });
                }
            }
        }
    }
}
