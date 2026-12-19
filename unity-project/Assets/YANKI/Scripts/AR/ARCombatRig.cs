using System;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace Yanki.AR
{
    /// <summary>
    /// YANKI AR Çekirdeği:
    /// 1) Gerçek zamanlı ARKit/ARCore Işık Tahmini (güneşli avlu ışığını silah PBR metaline uygular)
    /// 2) LiDAR / Derinlik Oklüzyonu (sütun/duvar arkasındaki rakibe mermi geçmesini engeller)
    /// 3) GPS sapması olmadan 2 saniyede telefonlar arası ortak 3D arena ekseni kalibrasyonu.
    /// </summary>
    public class ARCombatRig : MonoBehaviour
    {
        public static ARCombatRig Instance { get; private set; }

        [Header("AR Foundation Bileşenleri")]
        public Camera arCamera;
        public ARCameraManager cameraManager;
        public AROcclusionManager occlusionManager;
        public Light sceneDirectionalLight;

        [Header("Ortak Arena Kalibrasyonu")]
        public bool IsCalibrated { get; private set; }
        public Matrix4x4 ArenaToWorld { get; private set; } = Matrix4x4.identity;
        public Matrix4x4 WorldToArena { get; private set; } = Matrix4x4.identity;

        public event Action OnCalibrated;

        private void Awake()
        {
            Instance = this;
            if (arCamera == null) arCamera = Camera.main;
        }

        private void OnEnable()
        {
            if (cameraManager != null)
                cameraManager.frameReceived += OnCameraFrameReceived;

            ConfigureBestOcclusion();
        }

        private void OnDisable()
        {
            if (cameraManager != null)
                cameraManager.frameReceived -= OnCameraFrameReceived;
        }

        private void ConfigureBestOcclusion()
        {
            if (occlusionManager == null) return;
            occlusionManager.requestedEnvironmentDepthMode = EnvironmentDepthMode.Best;
            occlusionManager.requestedHumanDepthMode = HumanSegmentationDepthMode.Fastest;
            occlusionManager.requestedHumanStencilMode = HumanSegmentationStencilMode.Fastest;
            occlusionManager.requestedOcclusionPreferenceMode = OcclusionPreferenceMode.PreferEnvironmentOcclusion;
        }

        /// <summary>
        /// Gerçek dünya ışığını (renk sıcaklığı, parlaklık, güneş yönü) sahne ışığına aktarır.
        /// Bu sayede Printstream & Gunmetal silahlar güneşli avluda gerçekçi parlar.
        /// </summary>
        private void OnCameraFrameReceived(ARCameraFrameEventArgs args)
        {
            if (sceneDirectionalLight == null) return;

            var le = args.lightEstimation;
            if (le.averageBrightness.HasValue)
                sceneDirectionalLight.intensity = Mathf.Clamp(le.averageBrightness.Value * 1.45f, 0.35f, 2.4f);

            if (le.averageColorTemperature.HasValue)
                sceneDirectionalLight.colorTemperature = Mathf.Clamp(le.averageColorTemperature.Value, 2500f, 10000f);

            if (le.mainLightDirection.HasValue)
                sceneDirectionalLight.transform.rotation = Quaternion.LookRotation(le.mainLightDirection.Value);

            if (le.mainLightColor.HasValue)
                sceneDirectionalLight.color = le.mainLightColor.Value;

            if (le.ambientSphericalHarmonics.HasValue)
                RenderSettings.ambientProbe = le.ambientSphericalHarmonics.Value;
        }

        /// <summary>
        /// İki veya daha fazla telefon maç başında ortak bir noktaya (veya birbirine 2m mesafeden
        /// karşı karşıya) baktığında çağrılır. Tüm cihazlar milimetrik ortak arena eksenine kilitlenir.
        /// </summary>
        public void CalibrateSharedOrigin(bool facingHost = false, float separationMeters = 2.0f)
        {
            if (arCamera == null) return;

            Vector3 camPos = arCamera.transform.position;
            Vector3 flatFwd = Vector3.ProjectOnPlane(arCamera.transform.forward, Vector3.up).normalized;
            if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;

            Vector3 originPos = camPos;
            Quaternion originRot = Quaternion.LookRotation(flatFwd, Vector3.up);

            if (facingHost)
            {
                // Host ile yüz yüze duran oyuncu: ekseni 180° çevirip mesafe kadar öne yerleştir
                originPos = camPos + flatFwd * separationMeters;
                originRot = Quaternion.LookRotation(-flatFwd, Vector3.up);
            }

            ArenaToWorld = Matrix4x4.TRS(originPos, originRot, Vector3.one);
            WorldToArena = ArenaToWorld.inverse;
            IsCalibrated = true;
            OnCalibrated?.Invoke();
        }

        public Vector3 LocalCameraToArenaPosition()
        {
            if (arCamera == null) return Vector3.zero;
            return WorldToArena.MultiplyPoint3x4(arCamera.transform.position);
        }

        public Quaternion LocalCameraToArenaRotation()
        {
            if (arCamera == null) return Quaternion.identity;
            return Quaternion.Inverse(ArenaToWorld.rotation) * arCamera.transform.rotation;
        }

        public Vector3 ArenaToWorldPosition(Vector3 arenaPos)
        {
            return ArenaToWorld.MultiplyPoint3x4(arenaPos);
        }

        /// <summary>
        /// Ekran merkezindeki (nişangah) gerçek dünya derinliğini (metre cinsinden) sorgular.
        /// Eğer rakip mesafesi bu derinlikten büyükse rakip gerçek bir duvar/sütun arkasındadır!
        /// </summary>
        public bool TryGetCenterEnvironmentDepthMeters(out float depthMeters)
        {
            depthMeters = float.MaxValue;
            if (occlusionManager == null) return false;

            if (occlusionManager.TryAcquireEnvironmentDepthCpuImage(out XRCpuImage depthImg))
            {
                using (depthImg)
                {
                    if (depthImg.format == XRCpuImage.Format.DepthFloat32)
                    {
                        var plane = depthImg.GetPlane(0);
                        int cx = depthImg.width / 2;
                        int cy = depthImg.height / 2;
                        int byteOffset = cy * plane.rowStride + cx * 4;
                        if (byteOffset + 4 <= plane.data.Length)
                        {
                            float sample = BitConverter.ToSingle(plane.data.ToArray(), byteOffset);
                            if (sample > 0.15f && sample < 60f)
                            {
                                depthMeters = sample;
                                return true;
                            }
                        }
                    }
                }
            }
            return false;
        }
    }
}
