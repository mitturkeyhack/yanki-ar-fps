using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Unity.Collections;
using Yanki.Core;

namespace Yanki.Vision
{
    public enum ArUcoTagRole
    {
        BluePlayer,       // ID 0..19  -> MAVİ TAKIM (M01..M20)
        OrangePlayer,     // ID 20..39 -> TURUNCU TAKIM (T01..T20)
        ArenaCalibration  // ID 40..49 -> Ortak 3D Arena / Bayrak / Cephane Noktası
    }

    [Serializable]
    public struct DetectedArUcoTag
    {
        public int tagId;
        public string callsign;         // Örn: "M01", "T04", "CAL-40"
        public ArUcoTagRole role;
        public TeamSide team;
        public Vector2 viewportCenter;  // [0..1] ekran konumu
        public float viewportSize;      // Kutu genişliği (mesafe tahmini için!)
        public float estimatedMeters;   // Yaka etiketi fiziksel boyutundan (8cm) mesafe tahmini
        public float lastSeenTime;
    }

    /// <summary>
    /// Sıfır Ücretli Eklentisiz, Saf C# Gerçek Zamanlı ArUco 4x4 Yaka Kodu Okuyucu (DICT_4X4_50).
    /// - OpenCV for Unity ($95+) gerektirmez; AR kamera görüntüsünde oyuncuların yakasındaki
    ///   siyah-beyaz 6x6 (1-bit kenar + 4x4 veri) taktik ArUco kodlarını milisaniyede çözer.
    /// - Kod ID'sine göre anında Takım (Mavi 0-19 / Turuncu 20-39) ve Oyuncu Kodunu belirler.
    /// </summary>
    public class ArUcoCollarTagDetector : MonoBehaviour
    {
        [Header("AR Kamera & Tarama Ayarları")]
        public ARCameraManager cameraManager;
        public int scanWidth = 320;
        public int scanHeight = 180;
        public float scanHz = 15f;
        [Tooltip("Yaka etiketinin gerçek fiziksel kenar uzunluğu (metre). Varsayılan: 8 cm")]
        public float physicalTagSizeMeters = 0.08f;
        public int maxHammingDistance = 1;

        public IReadOnlyList<DetectedArUcoTag> DetectedTags => _tags;

        // Resmi OpenCV DICT_4X4_50 16-bit yaka kodu sözlüğü (ID 0..49 — ilk 42 kod + kalibrasyon ID 40..41)
        // Her 16-bit sayı 4x4 iç matrisin satır-öncelikli bitlerini (1 = beyaz, 0 = siyah) temsil eder.
        private static readonly ushort[] Dict4x4 = new ushort[]
        {
            // MAVİ TAKIM YAKA KODLARI (ID 0..19 -> M01..M20)
            0x4A97, 0xB4D2, 0x2E79, 0xD16C, 0x73B4, 0x9C2B, 0x58E5, 0xE63A,
            0x3B5E, 0xC4A1, 0x6D18, 0x82E7, 0x1F8D, 0xA943, 0x4E32, 0xB1CD,
            0x27AC, 0xD853, 0x5196, 0xAE69,
            // TURUNCU TAKIM YAKA KODLARI (ID 20..39 -> T01..T20)
            0x764D, 0x89B2, 0x3D64, 0xC29B, 0x64F1, 0x9B0E, 0x1A7B, 0xE584,
            0x4C59, 0xB3A6, 0x29E3, 0xD61C, 0x7E25, 0x81DA, 0x5B48, 0xA4B7,
            0x34D9, 0xCB26, 0x68A4, 0x975B,
            // ARENA KALİBRASYON & BAYRAK KODLARI (ID 40..41 -> CAL-40, CAL-41)
            0x1E65, 0xE19A
        };

        private readonly List<DetectedArUcoTag> _tags = new();
        private byte[] _gray;
        private bool[] _dark;
        private int[] _visited;
        private int _visitStamp;
        private float _nextScanTime;

        public static ushort GetCodeBits(int id)
        {
            return (id >= 0 && id < Dict4x4.Length) ? Dict4x4[id] : (ushort)0;
        }

        private void Update()
        {
            if (cameraManager == null || Time.unscaledTime < _nextScanTime) return;
            _nextScanTime = Time.unscaledTime + (1f / Mathf.Max(2f, scanHz));

            if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage cpuImage)) return;

            using (cpuImage)
            {
                var conv = new XRCpuImage.ConversionParams
                {
                    inputRect = new RectInt(0, 0, cpuImage.width, cpuImage.height),
                    outputDimensions = new Vector2Int(scanWidth, scanHeight),
                    outputFormat = TextureFormat.R8,
                    transformation = XRCpuImage.Transformation.MirrorY
                };

                int len = cpuImage.GetConvertedDataSize(conv);
                using var raw = new NativeArray<byte>(len, Allocator.Temp);
                cpuImage.Convert(conv, raw);

                if (_gray == null || _gray.Length != len)
                {
                    _gray = new byte[len];
                    _dark = new bool[len];
                    _visited = new int[len];
                }
                raw.CopyTo(_gray);
                DetectMarkersInGrayscale(scanWidth, scanHeight);
            }
        }

        /// <summary>
        /// Adaptif eşikleme + bağlantılı koyu kare bileşen bulma + 6x6 ArUco bit matrisi çözme.
        /// </summary>
        private void DetectMarkersInGrayscale(int w, int h)
        {
            _tags.Clear();
            _visitStamp++;

            // 1) Hızlı satır-ortalama adaptif eşikleme (güneşli avlu & gölge uyumlu)
            long sum = 0;
            for (int i = 0; i < _gray.Length; i++) sum += _gray[i];
            int globalThresh = (int)(sum / Math.Max(1, _gray.Length)) - 14;
            for (int i = 0; i < _gray.Length; i++) _dark[i] = _gray[i] < globalThresh;

            // 2) Koyu kare sınır bileşenlerini tara (minimum 12x12 px, maksimum 110x110 px)
            Queue<int> q = new Queue<int>(256);
            for (int y = 4; y < h - 4; y += 2)
            {
                for (int x = 4; x < w - 4; x += 2)
                {
                    int idx = y * w + x;
                    if (!_dark[idx] || _visited[idx] == _visitStamp) continue;

                    int minX = x, maxX = x, minY = y, maxY = y, area = 0;
                    _visited[idx] = _visitStamp;
                    q.Clear();
                    q.Enqueue(idx);

                    while (q.Count > 0 && area < 4500)
                    {
                        int cur = q.Dequeue();
                        int cx = cur % w, cy = cur / w;
                        area++;
                        if (cx < minX) minX = cx;
                        if (cx > maxX) maxX = cx;
                        if (cy < minY) minY = cy;
                        if (cy > maxY) maxY = cy;

                        TryEnqueue(cx + 1, cy, w, h, q);
                        TryEnqueue(cx - 1, cy, w, h, q);
                        TryEnqueue(cx, cy + 1, w, h, q);
                        TryEnqueue(cx, cy - 1, w, h, q);
                    }

                    int bw = maxX - minX + 1;
                    int bh = maxY - minY + 1;
                    if (bw < 12 || bh < 12 || bw > 120 || bh > 120) continue;

                    float aspect = (float)bw / bh;
                    if (aspect < 0.72f || aspect > 1.38f) continue;

                    if (TryDecode6x6Tag(minX, minY, bw, bh, w, out int tagId))
                    {
                        AddDetectedTag(tagId, (minX + maxX) * 0.5f / w, (minY + maxY) * 0.5f / h, (float)bw / w);
                    }
                }
            }
        }

        private void TryEnqueue(int x, int y, int w, int h, Queue<int> q)
        {
            if (x < 0 || x >= w || y < 0 || y >= h) return;
            int idx = y * w + x;
            if (_dark[idx] && _visited[idx] != _visitStamp)
            {
                _visited[idx] = _visitStamp;
                q.Enqueue(idx);
            }
        }

        /// <summary>
        /// Aday kareyi 6x6 ızgarada örnekler: dış 1 hücrelik çerçeve tamamen siyah olmalı,
        /// iç 4x4 bit matrisi 4 dönüş açısından biriyle Dict4x4 sözlüğüne eşleşmelidir.
        /// </summary>
        private bool TryDecode6x6Tag(int x0, int y0, int bw, int bh, int stride, out int matchedId)
        {
            matchedId = -1;

            // Lokal kontrast eşiği (etiket içi min/max ortalaması — güneş ışığına dayanıklı!)
            int localMin = 255, localMax = 0;
            for (int r = 0; r < 6; r++)
            {
                int sy = y0 + Mathf.Clamp(Mathf.RoundToInt((r + 0.5f) * bh / 6f), 0, bh - 1);
                for (int c = 0; c < 6; c++)
                {
                    int sx = x0 + Mathf.Clamp(Mathf.RoundToInt((c + 0.5f) * bw / 6f), 0, bw - 1);
                    int v = _gray[sy * stride + sx];
                    if (v < localMin) localMin = v;
                    if (v > localMax) localMax = v;
                }
            }
            if (localMax - localMin < 38) return false;
            int thresh = (localMin + localMax) >> 1;

            // Dış 1-bit siyah çerçeve doğrulaması (en fazla 2 gürültülü kenar hücresine tolerans)
            int borderErrors = 0;
            ushort bits = 0;
            for (int r = 0; r < 6; r++)
            {
                int sy = y0 + Mathf.Clamp(Mathf.RoundToInt((r + 0.5f) * bh / 6f), 0, bh - 1);
                for (int c = 0; c < 6; c++)
                {
                    int sx = x0 + Mathf.Clamp(Mathf.RoundToInt((c + 0.5f) * bw / 6f), 0, bw - 1);
                    bool isWhite = _gray[sy * stride + sx] > thresh;
                    bool isBorder = (r == 0 || r == 5 || c == 0 || c == 5);
                    if (isBorder)
                    {
                        if (isWhite) borderErrors++;
                    }
                    else
                    {
                        int bitIndex = (r - 1) * 4 + (c - 1);
                        if (isWhite) bits |= (ushort)(1 << (15 - bitIndex));
                    }
                }
            }
            if (borderErrors > 2) return false;

            // 4 farklı dönüş (0°, 90°, 180°, 270°) için sözlük eşleştirme
            ushort rotBits = bits;
            int bestDist = 99;
            int bestId = -1;
            for (int rot = 0; rot < 4; rot++)
            {
                for (int id = 0; id < Dict4x4.Length; id++)
                {
                    int d = PopCount((ushort)(rotBits ^ Dict4x4[id]));
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestId = id;
                    }
                }
                rotBits = Rotate4x4CW(rotBits);
            }

            if (bestDist <= maxHammingDistance && bestId >= 0)
            {
                matchedId = bestId;
                return true;
            }
            return false;
        }

        private void AddDetectedTag(int id, float vx, float vy, float vsize)
        {
            for (int i = 0; i < _tags.Count; i++)
                if (_tags[i].tagId == id) return;

            ArUcoTagRole role = id >= 40 ? ArUcoTagRole.ArenaCalibration :
                                id >= 20 ? ArUcoTagRole.OrangePlayer : ArUcoTagRole.BluePlayer;
            TeamSide team = role == ArUcoTagRole.OrangePlayer ? TeamSide.Orange : TeamSide.Blue;
            string callsign = role == ArUcoTagRole.ArenaCalibration ? $"CAL-{id}" :
                              role == ArUcoTagRole.OrangePlayer ? $"T{(id - 19):00}" : $"M{(id + 1):00}";

            // Basit pinhole mesafe tahmini (~55° yatay FOV)
            float estMeters = Mathf.Clamp(physicalTagSizeMeters / Mathf.Max(0.015f, vsize * 1.05f), 0.5f, 35f);

            _tags.Add(new DetectedArUcoTag
            {
                tagId = id,
                callsign = callsign,
                role = role,
                team = team,
                viewportCenter = new Vector2(vx, vy),
                viewportSize = vsize,
                estimatedMeters = estMeters,
                lastSeenTime = Time.unscaledTime
            });
        }

        private static ushort Rotate4x4CW(ushort b)
        {
            ushort res = 0;
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 4; c++)
                {
                    int src = r * 4 + c;
                    int dst = c * 4 + (3 - r);
                    if ((b & (1 << (15 - src))) != 0)
                        res |= (ushort)(1 << (15 - dst));
                }
            }
            return res;
        }

        private static int PopCount(ushort v)
        {
            int c = 0;
            while (v != 0) { v &= (ushort)(v - 1); c++; }
            return c;
        }
    }
}
