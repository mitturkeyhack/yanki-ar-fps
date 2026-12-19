using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Unity.Collections;
using Unity.Sentis;

namespace Yanki.Vision
{
    [Serializable]
    public struct DetectedPerson
    {
        public Rect viewportRect;          // Ekran normalize [0..1] vücut kutusu
        public Vector2 headViewportCenter; // Tahmini kafa merkezi (Headshot noktası!)
        public float headViewportRadius;   // Kafa vuruş yarıçapı
        public Vector2 collarCenter;       // Yaka/göğüs ArUco etiketi arama merkezi
        public float confidence;
        public int matchedArUcoId;         // -1 = eşleşmedi, 0-19 Mavi, 20-39 Turuncu
    }

    /// <summary>
    /// Cihaz İçi (On-Device) YOLOv8-Nano / MediaPipe İnsan & Kafa Algılayıcı (Unity Sentis).
    /// - İnternetsiz, iPhone Neural Engine & Android GPU/NNAPI üzerinde 15-30 FPS çalışır.
    /// - ARCameraManager'dan doğrudan ham kamera karesini alır, YOLO NMS uygulayıp
    ///   insan gövdesi, kafa (headshot) ve yaka (ArUco) koordinatlarını üretir.
    /// </summary>
    public class YoloPersonDetector : MonoBehaviour
    {
        [Header("AR Kamera & ONNX Model")]
        public ARCameraManager cameraManager;
        [Tooltip("YOLOv8n.onnx veya MediaPipe Pose/BlazePose ONNX modeli (Unity Sentis ModelAsset)")]
        public ModelAsset yoloOnnxModel;

        [Header("Performans & Eşik Ayarları")]
        public int inputSize = 320; // Mobil 60 FPS AR için ideal: 320x320 (hızlı & net)
        [Range(0.25f, 0.85f)] public float confidenceThreshold = 0.45f;
        [Range(0.20f, 0.75f)] public float nmsIouThreshold = 0.45f;
        public float inferenceHz = 15f;

        public IReadOnlyList<DetectedPerson> LatestPersons => _persons;
        public bool ModelLoaded => _worker != null;

        private Worker _worker;
        private Tensor<float> _inputTensor;
        private Texture2D _camTex;
        private float _nextInferTime;
        private readonly List<DetectedPerson> _persons = new();
        private readonly List<DetectedPerson> _candidates = new();

        private void OnEnable()
        {
            InitializeSentis();
        }

        private void OnDisable()
        {
            _worker?.Dispose();
            _worker = null;
            _inputTensor?.Dispose();
            _inputTensor = null;
            if (_camTex != null) { Destroy(_camTex); _camTex = null; }
        }

        private void InitializeSentis()
        {
            if (yoloOnnxModel == null) return;
            try
            {
                Model runtimeModel = ModelLoader.Load(yoloOnnxModel);
                BackendType backend = SystemInfo.supportsComputeShaders ? BackendType.GPUCompute : BackendType.CPU;
                _worker = new Worker(runtimeModel, backend);
                _inputTensor = new Tensor<float>(new TensorShape(1, 3, inputSize, inputSize));
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[YANKI Vision] Sentis model yüklenemedi: {ex.Message}");
            }
        }

        private void Update()
        {
            if (cameraManager == null || _worker == null) return;
            if (Time.unscaledTime < _nextInferTime) return;
            _nextInferTime = Time.unscaledTime + (1f / Mathf.Max(2f, inferenceHz));

            if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage cpuImage)) return;

            using (cpuImage)
            {
                var conv = new XRCpuImage.ConversionParams
                {
                    inputRect = new RectInt(0, 0, cpuImage.width, cpuImage.height),
                    outputDimensions = new Vector2Int(inputSize, inputSize),
                    outputFormat = TextureFormat.RGB24,
                    transformation = XRCpuImage.Transformation.MirrorY
                };

                int byteCount = cpuImage.GetConvertedDataSize(conv);
                using var raw = new NativeArray<byte>(byteCount, Allocator.Temp);
                cpuImage.Convert(conv, raw);

                if (_camTex == null || _camTex.width != inputSize)
                    _camTex = new Texture2D(inputSize, inputSize, TextureFormat.RGB24, false);

                _camTex.LoadRawTextureData(raw);
                _camTex.Apply(false, false);

                TextureConverter.ToTensor(_camTex, _inputTensor, new TextureTransform());
                _worker.Schedule(_inputTensor);

                using var output = (_worker.PeekOutput() as Tensor<float>)?.ReadbackAndClone();
                if (output != null)
                {
                    ParseYoloV8PersonOutput(output);
                }
            }
        }

        /// <summary>
        /// Standart YOLOv8 çıkış tensörünü [1, 84, N] çözümler ve sınıf 0 (insan) kutularını çıkarır.
        /// Kafa merkezi (üst %14) ve yaka/göğüs ArUco bölgesi (üst %28) otomatik hesaplanır.
        /// </summary>
        private void ParseYoloV8PersonOutput(Tensor<float> output)
        {
            _candidates.Clear();
            _persons.Clear();

            if (output.shape.rank < 3) return;
            int channels = output.shape[1]; // 84 (4 bbox + 80 COCO classes)
            int anchors = output.shape[2];  // 2100 (320px) veya 8400 (640px)
            if (channels < 5) return;

            float invSize = 1f / inputSize;
            for (int i = 0; i < anchors; i++)
            {
                // COCO Class 0 = "person" (index 4)
                float personScore = output[0, 4, i];
                if (personScore < confidenceThreshold) continue;

                float cx = output[0, 0, i] * invSize;
                float cy = 1f - (output[0, 1, i] * invSize); // Viewport Y yukarı pozitif
                float w = output[0, 2, i] * invSize;
                float h = output[0, 3, i] * invSize;

                Rect r = new Rect(
                    Mathf.Clamp01(cx - w * 0.5f),
                    Mathf.Clamp01(cy - h * 0.5f),
                    Mathf.Clamp01(w),
                    Mathf.Clamp01(h)
                );

                // MediaPipe / insan anatomisi oranları: kafa en üst %14, yaka etiketi üst %28
                Vector2 headCenter = new Vector2(r.center.x, Mathf.Clamp01(r.yMax - r.height * 0.13f));
                Vector2 collarCenter = new Vector2(r.center.x, Mathf.Clamp01(r.yMax - r.height * 0.28f));
                float headRad = Mathf.Clamp(Mathf.Min(r.width * 0.32f, r.height * 0.11f), 0.018f, 0.12f);

                _candidates.Add(new DetectedPerson
                {
                    viewportRect = r,
                    headViewportCenter = headCenter,
                    headViewportRadius = headRad,
                    collarCenter = collarCenter,
                    confidence = personScore,
                    matchedArUcoId = -1
                });
            }

            // Güven skoruna göre sırala ve Non-Maximum Suppression (NMS) uygula
            _candidates.Sort((a, b) => b.confidence.CompareTo(a.confidence));
            for (int i = 0; i < _candidates.Count; i++)
            {
                var cand = _candidates[i];
                bool suppressed = false;
                for (int j = 0; j < _persons.Count; j++)
                {
                    if (ComputeIoU(cand.viewportRect, _persons[j].viewportRect) > nmsIouThreshold)
                    {
                        suppressed = true;
                        break;
                    }
                }
                if (!suppressed) _persons.Add(cand);
            }
        }

        private static float ComputeIoU(Rect a, Rect b)
        {
            float x1 = Mathf.Max(a.xMin, b.xMin);
            float y1 = Mathf.Max(a.yMin, b.yMin);
            float x2 = Mathf.Min(a.xMax, b.xMax);
            float y2 = Mathf.Min(a.yMax, b.yMax);
            float inter = Mathf.Max(0f, x2 - x1) * Mathf.Max(0f, y2 - y1);
            float union = a.width * a.height + b.width * b.height - inter;
            return union > 1e-5f ? inter / union : 0f;
        }
    }
}
